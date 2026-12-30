using System;
using System.Linq;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class LivePlayerAudit
{
    private readonly record struct ReadChecks(int Seat, string Failed, int Total, int Units, int Cities,
        ulong? Army, ulong? Unit, string Definition,int CultureDenials);

    // A changed frame alone does not explain a refusal. Verify that the exact former selection
    // was unique in the old roster and is no longer present in a later complete own view.
    internal static bool UnitSelectionChanged(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong army, ulong unit, string definition)
    {
        var a = before.Meta;
        var b = after.Meta;
        if (a.GameId != b.GameId || a.LoadId != b.LoadId || string.IsNullOrWhiteSpace(b.LoadId) ||
            a.EmpireIndex != b.EmpireIndex || a.EmpireGuid != b.EmpireGuid || a.Turn != b.Turn ||
            a.SandboxFrame >= b.SandboxFrame || after.UnavailableSections.Count != 0 ||
            !ViewerUnitFacts.TryLocate(before, unit, out var old, out var prior) ||
            old.ArmyGuid != army || prior.DefinitionName != definition) return false;
        if (ViewerUnitFacts.TryLocate(after, unit, out var stack, out var row))
            return stack.ArmyGuid != army || row.DefinitionName != definition;
        return after.Military.OwnArmies.All(s => s.Units.All(u => u.UnitGuid != unit));
    }

    internal static bool UnitSelectionInvalidatedForRetry(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong army, ulong unit, string definition)
    {
        if (UnitSelectionChanged(before, after, army, unit, definition)) return true;
        // A GUID that remains present but is no longer uniquely locatable is an
        // invalidated context. It may be retried once, but never inspected by
        // selecting one duplicate arbitrarily.
        bool stillPresent = after?.Military?.OwnArmies?.Any(s => s?.Units?.Any(u => u?.UnitGuid == unit) == true) == true;
        return stillPresent && !ViewerUnitFacts.TryLocate(after, unit, out _, out _);
    }

    internal static bool ArmySelectionChanged(EmpireCompleteHumanView before, EmpireCompleteHumanView after, ulong army)
    {
        var oldRows = before?.Military?.OwnArmies?.Where(a => a?.ArmyGuid == army).Take(2).ToArray() ?? Array.Empty<ArmyCompleteState>();
        var nextRows = after?.Military?.OwnArmies?.Where(a => a?.ArmyGuid == army).Take(2).ToArray() ?? Array.Empty<ArmyCompleteState>();
        if (oldRows.Length != 1 || nextRows.Length != 1) return true;
        var old = oldRows[0];
        var next = nextRows[0];
        // A partially materialized roster can still pass the GUID count filter while
        // containing a null row. Treat that as invalidated context instead of allowing
        // the audit retry path to dereference an incomplete snapshot.
        if (old is null || next is null) return true;
        var beforeMeta = before?.Meta;
        var afterMeta = after?.Meta;
        if (beforeMeta is null || afterMeta is null) return true;
        if (old.OwnerEmpireIndex != beforeMeta.EmpireIndex || next.OwnerEmpireIndex != afterMeta.EmpireIndex) return true;
        return old.TileIndex != next.TileIndex || old.Column != next.Column || old.Row != next.Row;
    }

    // Only emit fixed categories. In particular, never print a response body, an object ID,
    // a definition name or an error code supplied by an upstream server.
    internal static string ReadFailure(ToolProcessOutcome result, string? marker)
    {
        if (result.AuditedActions.Count != 0) return "UnexpectedOrder";
        if (!result.Succeeded)
            return result.ErrorCode switch
            {
                "DefinitionInspectUnavailable" => "UnverifiedDefinition",
                "DefinitionInspectTimedOut" => "EvaluationTimeout",
                "DefinitionInspectEngineError" => "EvaluationFailed",
                // Ownership denial is a fairness boundary. Keep it distinct from a
                // transient frame/context materialization failure so the audit retry
                // gate can never turn a refusal into a retryable state.
                "ContextNotOwned" => "ContextNotOwned",
                "DefinitionNotFound" => "UnknownDefinition",
                "InvalidHexQuery" => "InvalidHexQuery",
                "InvalidCityOrTerritory" => "CityUnavailable",
                _ => "ReadRejected"
            };
        if (string.IsNullOrWhiteSpace(result.Feedback) || result.Feedback.StartsWith("Unknown tab")) return "MissingPanel";
        if (result.Feedback.Contains("GodOmniscient")) return "ViewerScope";
        return marker != null && !result.Feedback.Contains(marker) ? "MissingUnitReference" : "";
    }

    // Eliminated seats retain a historical culture list. LiveEffectPanel.Culture
    // must still refuse a live effect lookup. An empty result, a different error,
    // or successful access is not an acceptable substitute for this refusal.
    internal static bool ExpectedInactiveCultureDenial(EmpireCompleteHumanView source,ToolProcessOutcome result)=>
        source.Meta is { IsAlive:false,EmpireIndex:>=0,Turn:>0,WorldSeed:null } &&
        source.UnavailableSections is {Count:0} && ReferenceEquals(source,result.UpdatedView) &&
        result is {Succeeded:false,ErrorCode:"EffectTargetUnavailable",TargetKey:"cultures",AuditedActions.Count:0} &&
        result.Feedback=="ERROR [EffectTargetUnavailable]: Copy a visible culture, legacy trait, emblematic quarter or unit ID from your cultures panel. For a shared item use effects:<FactionName>:<memberId> with both IDs from the same card.";

    // Invoke the same handler and argument parser as the model. Only fixed read-only probes.
    // No model profile, notes directory, recorder, spectator data or other seats' entities.
    private static async Task<ReadChecks> CheckPlayerToolsAsync(BridgeApiClient bridge,
        EmpireCompleteHumanView view, ManualRepository manuals, CancellationToken ct)
    {
        var seat = view.Meta.EmpireIndex;
        var ctx = new ToolSessionContext(view.Meta.Turn, seat, new ArenaMatchConfig(), bridge, manuals,
            null!, PlayerCounters.LiveStandings(view));
        var handler = new InspectionAndMetaToolHandler();
        int calls = 0, units = 0, cities = 0, denials=0;
        string failed = "";
        async Task Check(string tool, object parameters, string? marker = null,bool inactiveEffect=false)
        {
            if (failed.Length != 0) return;
            ct.ThrowIfCancellationRequested();
            var spec = TurnToolCatalog.AllSpecs[tool];
            if (spec.Cardinality != ToolCardinalityKind.ReadOnlyInspection ||
                !EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(tool))
                throw new AuditFailure("Tool is outside the read-only set.");
            var call = new LlmToolCall { Id = $"read-{++calls}", Name = tool,
                ArgumentsJson = JsonSerializer.Serialize(parameters) };
            var args = TurnToolCatalog.ParseArgumentsToStringMap(tool, call.ArgumentsJson);
            var result = await handler.ExecuteAsync(ctx, call, spec, args, view, ct);
            if(inactiveEffect){
                if(tool!="view_panel" || args.GetValueOrDefault("tab")!="cultures" ||
                    args.GetValueOrDefault("targetId")?.StartsWith("effects:",StringComparison.Ordinal)!=true ||
                    !ExpectedInactiveCultureDenial(view,result))failed="view_panel.cultures [InactiveScopeMismatch]";
                else denials++;
                return;
            }
            string reason = ReadFailure(result, marker);
            if (reason.Length != 0)
            {
                // Limit output to the fixed probe name and local error categories.
                // Never echo a target selector or untrusted failure text.
                string label=tool;
                if(tool=="view_panel"){
                    string tab=args.GetValueOrDefault("tab")??"";
                    if(tab is "empire" or "rules" or "civics" or "religion" or "diplomacy" or "cultures" or "cities")
                        label+="."+tab;
                    if(reason=="ReadRejected" && result.ErrorCode is "InvalidPage" or "CityControlUnavailable" or
                        "InvalidToolArguments" or "UnknownRulesSection" or "InvalidTarget" or "InvalidCultureTarget" or
                        "NoSelectedEmpire" or "InvalidEmpire" or "InvalidEmpireSelection" or "InvalidArguments")
                        reason=result.ErrorCode;
                }
                failed=$"{label} [{reason}]";
            }
        }

        await Check("view_panel", new { tab = "empire" });
        await Check("view_panel", new { tab = "rules" }, $"T{view.Meta.Turn} | E{seat}");
        await Check("view_panel", new { tab = "civics" });
        await Check("view_panel", new { tab = "religion" });
        await Check("view_panel", new { tab = "diplomacy" });
        var faction = view.EraAndCulture.NextEraCultureOptions
            .Where(c => !string.IsNullOrWhiteSpace(c.FactionName) && c.FactionName != view.EraAndCulture.CurrentFactionName)
            .OrderBy(c => c.LegacyTraitEffects.Count + c.EmblematicQuarterEffects.Count).FirstOrDefault();
        await Check("view_panel", new { tab = "cultures" });
        if (faction != null)
            await Check("view_panel", new { tab = "cultures", targetId = "effects:" + faction.FactionName },
                $"## Culture effects | {faction.FactionName} | E{seat} T{view.Meta.Turn}",inactiveEffect:!view.Meta.IsAlive);
        await Check("map_atlas", new { scope = "all" });
        UnitCompleteState? selection = null;
        ArmyCompleteState? army = null;
        // Select only a uniquely locatable own unit. A duplicate GUID is a
        // legitimate ambiguity in a transitional snapshot and must not be
        // converted into a false ownership failure by this read-only audit.
        foreach (var candidateArmy in view.Military.OwnArmies)
        {
            if (candidateArmy == null || candidateArmy.ArmyGuid == 0 || candidateArmy.Units == null) continue;
            foreach (var candidateUnit in candidateArmy.Units)
            {
                if (candidateUnit?.UnitGuid is not ulong candidateId || candidateId == 0 ||
                    string.IsNullOrWhiteSpace(candidateUnit.DefinitionName) ||
                    !ViewerUnitFacts.TryLocate(view, candidateId, out var locatedArmy, out var locatedUnit) ||
                    !ReferenceEquals(locatedArmy, candidateArmy) || !ReferenceEquals(locatedUnit, candidateUnit)) continue;
                army = candidateArmy;
                selection = candidateUnit;
                break;
            }
            if (army != null) break;
        }
        if (army != null && selection != null)
        {
            var id = selection.UnitGuid!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await Check("map_hex", new { armyId = army.ArmyGuid.ToString(), radius = 1 });
            await Check("inspect_definition", new { definitionType = "unit", definitionName = selection.DefinitionName,
                contextArmyId = army.ArmyGuid.ToString(), contextUnitId = id }, $"unitId=`{id}`");
            units = 1;
        }
        var city = view.Settlements.FirstOrDefault(s => s.Status == "City" && s.SettlementGuid != 0);
        if (city != null)
        {
            await Check("view_panel", new { tab = "cities", targetId = $"{city.SettlementGuid}:workforce" });
            await Check("map_city", new { cityId = city.SettlementGuid.ToString(), compact = true });
            cities = 2;
        }
        return new(seat, failed, calls, units, cities, army?.ArmyGuid,
            selection?.UnitGuid, selection?.DefinitionName ?? "",denials);
    }
}
