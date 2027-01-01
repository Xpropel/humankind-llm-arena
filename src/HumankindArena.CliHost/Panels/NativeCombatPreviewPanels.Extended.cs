using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class NativeCombatPreviewPanels
{
    private static string EmpireOrUnknown(int? empireIndex) =>
        empireIndex.HasValue ? $"E{empireIndex.Value.ToString(CultureInfo.InvariantCulture)}" : "unknown";

    private static void AppendCombatBreakdownLines(StringBuilder sb, List<CombatBreakdownLineDto>? lines)
    {
        if (lines == null)
        {
            sb.AppendLine("- Breakdown Lines: unknown");
            return;
        }
        if (lines.Count == 0)
        {
            sb.AppendLine("- Breakdown Lines (0): none");
            return;
        }
        sb.AppendLine($"### Breakdown Lines ({lines.Count})");
        for (int i = 0; i < lines.Count; i++)
        {
            var row = lines[i];
            if (row == null)
            {
                sb.AppendLine($"- #{i + 1}: unknown");
                continue;
            }
            string label = row.Line == null
                ? "unknown"
                : (string.IsNullOrWhiteSpace(row.Line) ? "(empty)" : CleanMarkupOrEmpty(row.Line));
            string? rawBase = row.BaseValue?.Trim();
            bool hasBaseValue = !string.IsNullOrEmpty(rawBase) &&
                                !string.Equals(rawBase, "None", StringComparison.OrdinalIgnoreCase);
            if (hasBaseValue)
                sb.AppendLine($"- `{Signed(row.GainExact)}` | BaseValue=`{TextVal(row.BaseValue)}` | {label}");
            else
                sb.AppendLine($"- `{Signed(row.GainExact)}` | {label}");
        }
    }

    private static string FormatAntiAir(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, AntiAirStrengthPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Anti-Air Strength Breakdown", view, resp));
        sb.AppendLine($"- Empire: `E{p.EmpireIndex}` | TerritoryIndex: `{p.TerritoryIndex}`");
        if (p.EmpireIndex!=view.Meta.EmpireIndex && CombatPreviewChecks.CurrentAntiAir(view))
        {
            if (p.TotalDisplay!=null)sb.AppendLine("- Pin total "+CleanMarkupOrEmpty(p.TotalDisplay));
            foreach(var line in p.Lines)sb.AppendLine("- "+CleanMarkupOrEmpty(line.Line));
            sb.AppendLine(ReadOnlyFooter);
            return sb.ToString().TrimEnd();
        }
        sb.AppendLine($"- TotalAntiAirStrength: `{Num(p.TotalAntiAirStrengthExact)}`");
        if (p.EmpireIndex == view.Meta.EmpireIndex && p.TotalAntiAirStrengthExact <= 0m)
            sb.AppendLine("- Note: own attached territory reports `<= 0` air defense strength (no active anti-air defense here; foreign territory air-defense errors stay uniformly opaque for FoW privacy).");
        AppendCombatBreakdownLines(sb, p.Lines);
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    public static string? FormatAntiAirUnavailableHint(EmpireCompleteHumanView? view, NativeCombatQueryResponse? resp)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || resp?.Selection == null)
            return null;
        if (!string.Equals(resp.Selection.Kind, CombatPreviewChecks.AntiAirKind, StringComparison.Ordinal))
            return null;
        bool isOwnTarget = !resp.Selection.EmpireIndex.HasValue || resp.Selection.EmpireIndex.Value == view.Meta.EmpireIndex;
        if (!isOwnTarget)
            return null;
        if (!string.IsNullOrWhiteSpace(resp.Error) &&
            resp.Error.Contains("NoAirDefenseInTerritory", StringComparison.OrdinalIgnoreCase))
        {
            return "NoAirDefenseInTerritory: own attached territory reports <= 0 air defense strength " +
                   "(no active anti-air defense here; foreign territory air-defense errors remain uniformly opaque for FoW privacy).";
        }
        return null;
    }

    public static string FormatOfflineBombardPreviewUnavailable() =>
        $"ERROR [PreviewUnavailable]: Live connected Bridge session is required to compute `bombard:` previews " +
        $"(native RequestBombardPreview cannot run offline, distinct from offline `{EnginePanelInspector.LiveRulesSidecarFileName}` / `{EnginePanelInspector.TechTreeSidecarFileName}` sidecars); " +
        "no offline preview data is fabricated. No order sent.";

    private static string FormatRansackTradeNode(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, RansackTradeNodePreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Ransack Trade Node Preview", view, resp));
        sb.AppendLine($"- TargetTile: {FormatTile(view, p.TargetTileIndex, p.Column, p.Row)} | HasTarget: `{BoolVal(p.HasTarget)}`");
        if (p.HasTarget == true)
        {
            sb.AppendLine($"- InitiatorEmpire: `{EmpireOrUnknown(p.InitiatorEmpireIndex)}` | TargetEmpire: `{EmpireOrUnknown(p.TargetEmpireIndex)}`");
            sb.AppendLine(
                $"- EstimatedRewards: Food=`{Num(p.FoodRewardEstimatedExact)}`, Science=`{Num(p.ScienceRewardEstimatedExact)}`, " +
                $"Money=`{Num(p.MoneyRewardEstimatedExact)}`, Fame=`{Num(p.FameRewardEstimatedExact)}`, " +
                $"Influence=`{Num(p.InfluenceRewardEstimatedExact)}`, Population=`{Num(p.PopulationRewardEstimatedExact)}`");
            sb.AppendLine(
                $"- WarSupportDelta: Initiator=`{Signed(p.DiplomaticMoralGainForInitiatorExact)}`, " +
                $"Target=`{Signed(p.DiplomaticMoralGainForTargetExact)}`");
        }
        else
        {
            sb.AppendLine("- Target Evaluation: none");
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatStealTarget(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, StealTargetPreviewDto p, bool replyOnly)
    {
        var sb = new StringBuilder(384);
        sb.AppendLine(Header("Steal Territory Target Preview", view, resp));
        sb.AppendLine("For trade route targets use view_panel(tab=military, targetId=leech:<armyId>:<territoryIndex>).");
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}` | TerritoryIndex: `{p.TerritoryIndex}`");
        sb.AppendLine($"- HasStealableTarget: `{BoolVal(p.HasStealableTarget)}`");
        string tileLine = p.StealableTileIndex.HasValue
            ? FormatVerifiedTile(view, p.StealableTileIndex.Value, p.Column, p.Row, p.TerritoryIndex)
            : "none";
        sb.AppendLine($"- StealableTile: {tileLine}");
        if (p.HasStealableTarget == false)
            sb.AppendLine("- VisibilityNote: no visible target currently (hidden vs absent cannot be distinguished)");
        else if (p.HasStealableTarget == true)
            sb.AppendLine("- Note: HasStealableTarget=True reports territory eligibility only. "+
                TerritoryActionAdvice.ForRead(view,p.ArmyGuid,resp.SandboxFrame,replyOnly));
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatLeechTargets(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, LeechTargetsPreviewDto p, bool replyOnly)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Trade Leech Targets Preview", view, resp));
        sb.AppendLine("Only currently visible trade targets are shown. An empty list gives no information about hidden routes. " +
            (replyOnly ? "Trade theft orders are unavailable in this reply."
                       : "Confirm the army's position before using agent_action(op=steal_trade)."));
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
                sb.AppendLine(
                    $"- {FormatVerifiedTile(view, t.TileIndex, t.Column, t.Row, p.TerritoryIndex)} | CanLeech=`{BoolVal(t.CanLeech)}` | " +
                    $"FailureFlags=`{FlagsVal(t.FailureFlags)}`");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatStealingTrade(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, StealingTradeBreakdownPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine(Header("Stealing Trade Breakdown", view, resp));
        sb.AppendLine($"- StealingTradeInfoIndex: `{p.StealingTradeInfoIndex}` | ArmyGuid: `{UlongVal(p.ArmyGuid)}`");
        sb.AppendLine(
            $"- Tile: {FormatTile(view, p.TileIndex, p.Column, p.Row)} | IsStealing: `{BoolVal(p.IsStealing)}` | " +
            $"SetupDurationRemaining: `{IntVal(p.SetupDurationRemaining)}`");
        if (p.KnownEmpires == null)
        {
            sb.AppendLine("- Known Leeched Empires: unknown");
        }
        else if (p.KnownEmpires.Count == 0)
        {
            sb.AppendLine("- Known Leeched Empires (0): none");
        }
        else
        {
            sb.AppendLine($"### Known Leeched Empires ({p.KnownEmpires.Count})");
            for (int i = 0; i < p.KnownEmpires.Count; i++)
            {
                var emp = p.KnownEmpires[i];
                if (emp == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                sb.AppendLine(
                    $"- E{emp.EmpireIndex} | OverallResources=`{IntVal(emp.OverallResources)}` | " +
                    $"DifferentResources=`{IntVal(emp.NumberOfDifferentResources)}` | " +
                    $"IsFrozen=`{BoolVal(emp.IsFrozen)}` | IsStolen=`{BoolVal(emp.IsStolen)}`");
                if (emp.Resources == null)
                {
                    sb.AppendLine("  - Resources: unknown");
                }
                else if (emp.Resources.Count == 0)
                {
                    sb.AppendLine("  - Resources (0): none");
                }
                else
                {
                    for (int r = 0; r < emp.Resources.Count; r++)
                    {
                        var res = emp.Resources[r];
                        if (res == null)
                        {
                            sb.AppendLine($"  - #{r + 1}: unknown");
                            continue;
                        }
                        sb.AppendLine(
                            $"  - `{TextVal(res.ResourceName)}` [idx={res.ResourceIndex}]: MaxTransit=`{res.MaxTransit}`");
                    }
                }
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatManipulatedStatus(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, ManipulatedStatusPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine(Header("Manipulated Status Effects Preview", view, resp));
        sb.AppendLine($"- SettlementGuid: `{p.SettlementGuid}`");
        if (p.Categories == null)
        {
            sb.AppendLine("- Status Categories: unknown");
        }
        else if (p.Categories.Count == 0)
        {
            sb.AppendLine("- Status Categories (0): none");
        }
        else
        {
            sb.AppendLine($"### Status Categories ({p.Categories.Count})");
            for (int i = 0; i < p.Categories.Count; i++)
            {
                var cat = p.Categories[i];
                if (cat == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                sb.AppendLine($"#### Category: `{TextVal(cat.Category)}`");
                AppendTextList(sb, "Effects", cat.EffectLines);
                AppendTextList(sb, "Cost Modifiers", cat.CostModifierLines);
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static void AppendTextList(StringBuilder sb, string label, List<string>? lines)
    {
        if (lines == null)
        {
            sb.AppendLine($"- {label}: unknown");
            return;
        }
        if (lines.Count == 0)
        {
            sb.AppendLine($"- {label} (0): none");
            return;
        }
        sb.AppendLine($"- {label} ({lines.Count}):");
        for (int i = 0; i < lines.Count; i++)
        {
            string? raw = lines[i];
            string text = raw == null
                ? "unknown"
                : (string.IsNullOrWhiteSpace(raw) ? "(empty)" : CleanMarkupOrEmpty(raw));
            sb.AppendLine($"  - {text}");
        }
    }

    private static string FormatTerritoryStealthBreakdown(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, TerritoryStealthBreakdownPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Territory Stealth Detection Breakdown", view, resp));
        sb.AppendLine($"- TerritoryIndex: `{p.TerritoryIndex}`");
        AppendCombatBreakdownLines(sb, p.Lines);
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatNuclearReadiness(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, NuclearReadinessPreviewDto p, bool replyOnly)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Nuclear Readiness Preview", view, resp));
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
                sb.AppendLine($"- unitId=`{u.UnitGuid}` | CanLaunch=`{BoolVal(u.CanLaunch)}` | FailureFlags=`{FlagsVal(u.FailureFlags)}`");
            }
        }
        if (p.TargetTileIndex.HasValue)
        {
            sb.AppendLine("### Target Tile Check");
            sb.AppendLine($"- TargetTile: {FormatTile(view, p.TargetTileIndex.Value, p.TargetColumn, p.TargetRow)}");
            sb.AppendLine($"- TargetExists: `{BoolVal(p.TargetExists)}` | CanStrikeTarget: `{BoolVal(p.CanStrikeTarget)}`");
            string targetFlags = p.TargetExists == false && p.TargetFailureFlags == null
                ? "not evaluated (TargetExists=false)"
                : FlagsVal(p.TargetFailureFlags);
            sb.AppendLine($"- TargetFailureFlags: `{targetFlags}`");
            if (p.WillDeclareWar.HasValue)
            {
                string warNote = p.WillDeclareWar.Value
                    ? (replyOnly ? " (war declaration required first, no automatic declaration)"
                                 : " (declaring war first is required before `air_command(op=\"nuclear_strike\")` can launch — it does NOT auto-declare war)")
                    : string.Empty;
                sb.AppendLine($"- WarDeclarationRequiredFirst (WillDeclareWar): `{BoolVal(p.WillDeclareWar)}`{warNote}");
            }
        }
        bool hasMissingNuclearAbility =
            (p.Units?.Any(u => u != null && !string.IsNullOrWhiteSpace(u.FailureFlags) &&
                               u.FailureFlags.Contains("SelectionDontHaveAbility", StringComparison.OrdinalIgnoreCase)) == true) ||
            (!string.IsNullOrWhiteSpace(p.TargetFailureFlags) &&
             p.TargetFailureFlags.Contains("SelectionDontHaveAbility", StringComparison.OrdinalIgnoreCase));
        AppendNuclearLaunchStep(sb, view, p, replyOnly);
        if (hasMissingNuclearAbility)
            AppendNuclearAbilityAndSiloGuidance(sb, view, p, replyOnly);
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static bool TryResolveNuclearCoords(
        EmpireCompleteHumanView? view, NuclearReadinessPreviewDto p, out int col, out int row)
    {
        col = 0;
        row = 0;
        if (!p.TargetTileIndex.HasValue || p.TargetTileIndex.Value < 0)
            return false;
        int tileIndex = p.TargetTileIndex.Value;
        var meta = view?.Meta;
        if (meta != null && meta.WorldWidth > 0 && meta.WorldHeight > 0 &&
            tileIndex < (long)meta.WorldWidth * meta.WorldHeight)
        {
            int c = tileIndex % meta.WorldWidth;
            int r = tileIndex / meta.WorldWidth;
            if ((p.TargetColumn.HasValue || p.TargetRow.HasValue) &&
                (!p.TargetColumn.HasValue || !p.TargetRow.HasValue || p.TargetColumn.Value != c || p.TargetRow.Value != r))
                return false;
            col = c;
            row = r;
            return true;
        }
        if (p.TargetColumn.HasValue && p.TargetRow.HasValue && p.TargetColumn.Value >= 0 && p.TargetRow.Value >= 0)
        {
            col = p.TargetColumn.Value;
            row = p.TargetRow.Value;
            return true;
        }
        return false;
    }

    private static void AppendNuclearLaunchStep(
        StringBuilder sb, EmpireCompleteHumanView? view, NuclearReadinessPreviewDto p, bool replyOnly)
    {
        if (p.SquadronGuid == 0UL)
            return;

        var readyIds = p.Units == null
            ? new List<ulong>()
            : p.Units
                .Where(u => u != null && u.CanLaunch == true && u.UnitGuid != 0UL)
                .Select(u => u.UnitGuid)
                .Distinct()
                .ToList();

        if (replyOnly)
        {
            sb.AppendLine("- Air orders are unavailable in this reply.");
            if (readyIds.Count > 0 && !p.TargetTileIndex.HasValue)
                sb.AppendLine($"- Inspect a live-visible target with `view_panel(tab=\"military\", targetId=\"nuclear:{p.SquadronGuid}:<x>,<y>\")`.");
            if (readyIds.Count > 0 && p.TargetTileIndex.HasValue && p.CanStrikeTarget == true && !p.WillDeclareWar.HasValue)
                sb.AppendLine("- WarDeclarationRequiredFirst (WillDeclareWar): `unknown`");
            return;
        }

        sb.AppendLine("### Launch Step");
        if (readyIds.Count == 0)
        {
            sb.AppendLine("- No unit in this preview reports `CanLaunch=true`; resolve unit `FailureFlags` before calling `air_command(op=\"nuclear_strike\")`.");
            return;
        }

        // Standalone archived previews can lack a player roster. A live preview
        // may list only some members, but each must still belong to this squadron.
        if (view?.Military?.OwnSquadrons?.Count > 0 || !string.IsNullOrEmpty(view?.Meta?.BridgeVersion))
        {
            var squadron = FieldIdentity.Squadron(view, p.SquadronGuid);
            bool busy = squadron is { IsLockedByBattle: true } or { IsLockedByAirStrike: true };
            var roster = FormationRoster.Select(view, true, p.SquadronGuid);
            if (busy || roster == null || p.Units is not { } members ||
                members.Any(u => u == null || !roster.Units.Contains(u.UnitGuid)) ||
                members.Select(u => u.UnitGuid).Distinct().Count() != members.Count)
            {
                sb.AppendLine(busy
                    ? "- Squadron lock reported. This preview does not confirm a launch."
                    : "- Squadron roster unconfirmed. This preview does not confirm a launch.");
                if (p.TargetTileIndex.HasValue && p.CanStrikeTarget == true && !p.WillDeclareWar.HasValue)
                    sb.AppendLine("- Note: `WillDeclareWar` is `unknown` for this target tile.");
                return;
            }
        }

        string selectedUnit = readyIds[0].ToString(CultureInfo.InvariantCulture);
        string extraUnitsNote = readyIds.Count > 1
            ? $" (exactly one `unitId` per launch; other ready unitIds: {string.Join(", ", readyIds.Skip(1))})"
            : string.Empty;

        if (!p.TargetTileIndex.HasValue)
        {
            sb.AppendLine($"- Ready unitId: `{selectedUnit}`{extraUnitsNote}. Check a live-visible target tile with `view_panel(tab=\"military\", targetId=\"nuclear:{p.SquadronGuid}:<x>,<y>\")`.");
            sb.AppendLine($"- Launch call template (once target check reports `CanStrikeTarget=true`): `air_command(op=\"nuclear_strike\", squadronId=\"{p.SquadronGuid}\", units=\"{selectedUnit}\", x=<x>, y=<y>)`.");
            return;
        }

        bool hasCoords = TryResolveNuclearCoords(view, p, out int col, out int row);
        string coordArgs = hasCoords ? $"x={col}, y={row}" : "x=<x>, y=<y>";

        if (p.WillDeclareWar == true)
        {
            string afterWarNote = p.CanStrikeTarget == true
                ? "Target is otherwise eligible."
                : "Re-run this target preview after war is declared to verify no other blocker remains.";
            sb.AppendLine($"- Blocked until war is declared first (`WillDeclareWar=true`). {afterWarNote} Call template after declaring war: `air_command(op=\"nuclear_strike\", squadronId=\"{p.SquadronGuid}\", units=\"{selectedUnit}\", {coordArgs})`{extraUnitsNote}.");
            return;
        }

        if (p.CanStrikeTarget == true && p.TargetExists != false && hasCoords)
        {
            sb.AppendLine($"- Executable launch call: `air_command(op=\"nuclear_strike\", squadronId=\"{p.SquadronGuid}\", units=\"{selectedUnit}\", x={col}, y={row})`{extraUnitsNote}. Still subject to LiveVisible and order checks.");
            if (!p.WillDeclareWar.HasValue)
                sb.AppendLine("- Note: `WillDeclareWar` is `unknown` for this target tile; verify diplomatic status before launching.");
            return;
        }

        if (p.CanStrikeTarget == false)
        {
            string targetFlags = p.TargetExists == false && p.TargetFailureFlags == null
                ? "not evaluated (TargetExists=false)"
                : FlagsVal(p.TargetFailureFlags);
            sb.AppendLine($"- Blocked on this target tile (`CanStrikeTarget=false`, `TargetFailureFlags={targetFlags}`); resolve the target blocker or choose another live-visible tile before launching.");
            return;
        }

        sb.AppendLine($"- Target readiness is incomplete (`CanStrikeTarget={BoolVal(p.CanStrikeTarget)}`); confirm verified tile coordinates and `CanStrikeTarget=true` before calling `air_command(op=\"nuclear_strike\", squadronId=\"{p.SquadronGuid}\", units=\"{selectedUnit}\", {coordArgs})`.");
    }

    private static void AppendNuclearAbilityAndSiloGuidance(
        StringBuilder sb, EmpireCompleteHumanView view, NuclearReadinessPreviewDto p, bool replyOnly)
    {
        sb.AppendLine("### Nuclear Capability & Silo Guidance");
        sb.AppendLine(
            "- `SelectionDontHaveAbility`: nuclear strikes require a unit with `UnitAbility_NuclearStrike` " +
            "(`NuclearStrike` tag — e.g. a Nuclear/Thermonuclear Missile or nuclear-capable delivery bomber); " +
            "standard fighters/bombers without that ability cannot launch nuclear strikes.");

        int? seat = view?.Meta != null && view.Meta.EmpireIndex >= 0 ? (int?)view.Meta.EmpireIndex : null;
        int? width = view?.Meta != null && view.Meta.WorldWidth > 0 ? (int?)view.Meta.WorldWidth : null;
        int? height = view?.Meta != null && view.Meta.WorldHeight > 0 ? (int?)view.Meta.WorldHeight : null;
        long worldSize = width is int w && height is int h ? (long)w * h : 0L;
        string FormatSiloTile(int tile) =>
            width is int fw && tile >= 0 && (worldSize == 0L || tile < worldSize)
                ? $"({tile % fw},{tile / fw})"
                : $"tile={tile}";

        var ownSquadrons = seat is int seatIdx
            ? (view?.Military?.OwnSquadrons ?? new List<SquadronCompleteState>())
                .Where(s => s != null && s.OwnerEmpireIndex == seatIdx && s.SquadronGuid != 0UL)
                .ToList()
            : new List<SquadronCompleteState>();

        var siloTiles = (view?.Military?.MissileSiloTileIndices ?? new List<int>())
            .Where(t => t >= 0 && (worldSize == 0L || t < worldSize))
            .Distinct()
            .ToList();
        if (siloTiles.Count > 0)
        {
            var siloEntries = new List<string>(siloTiles.Count);
            foreach (int tile in siloTiles)
            {
                var stationed = ownSquadrons.Where(s => s.TileIndex == tile).ToList();
                string occ = stationed.Count > 0
                    ? " [" + string.Join(", ", stationed.Select(s => $"squadronId={s.SquadronGuid}({s.UnitCount}u)")) + "]"
                    : " [empty]";
                siloEntries.Add(FormatSiloTile(tile) + occ);
            }
            sb.AppendLine($"- Own Missile Silos ({siloTiles.Count}): {string.Join(", ", siloEntries)}");
        }
        else
        {
            sb.AppendLine(replyOnly ? "- Own Missile Silos (0): none listed."
                : "- Own Missile Silos (0): none listed (build a Missile Silo and produce a nuclear-capable missile to launch nuclear strikes).");
        }

        var nuclearSquadrons = new List<string>();
        foreach (var sq in ownSquadrons)
        {
            var nukeUnits = (sq.Units ?? new List<UnitCompleteState>())
                .Where(u => u != null && u.UnitGuid is ulong ug && ug != 0UL &&
                            FieldOperationRules.TagMatches(u, "nuclear_strike"))
                .Select(u => u.UnitGuid!.Value)
                .ToList();
            if (nukeUnits.Count > 0)
            {
                string coord = sq.Column >= 0 && sq.Row >= 0 ? $" @ ({sq.Column},{sq.Row})" : string.Empty;
                nuclearSquadrons.Add($"squadronId={sq.SquadronGuid}{coord} [unitIds: {string.Join(", ", nukeUnits)}]");
            }
        }
        if (nuclearSquadrons.Count > 0)
        {
            sb.AppendLine($"- Own nuclear-capable squadrons: {string.Join("; ", nuclearSquadrons)}");
        }
        else if (p.Units?.Any(u => u?.CanLaunch == true) != true)
        {
            sb.AppendLine("- Own nuclear-capable squadrons: none currently owned in live squadrons.");
        }
    }
}
