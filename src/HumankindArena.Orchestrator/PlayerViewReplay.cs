using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>Offline, host-only regression harness. No orders, API calls, transcript output or notebook writes.</summary>
internal static class PlayerViewReplay
{
    internal static int Run(string[] args, CancellationToken token)
    {
        bool bank=args.Length is 3 or 4 && args[0]=="--openings";
        bool light=bank && args.Length==4 && args[3]=="--palette-only";
        bool journey=args.Length==2 && args[0] is "--journey" or "--battle-phases";
        if (!bank && !journey && args.Length!=1 || bank && args.Length==4 && !light)
            throw new ArgumentException("Usage: audit-views <runDirectory> | --journey <recording> | --battle-phases <recording> | --openings <bank> <out.csv> [--palette-only]");
        string root=Path.GetFullPath(args[bank||journey ? 1 : 0]);
        var inputs=bank ? OpeningReplay.Inputs(root,token) :
            journey ? NativeReplay.Inputs(root,args[0]=="--battle-phases",token) : MatchInputs(root);
        OpeningPalette? totals=bank?new():null;
        var manuals = new ManualRepository();
        var counts = new SortedDictionary<int, int>();
        int failed = 0, maximum = 0, legacy = 0, legacySeeds = 0, foggedDistricts = 0;
        int ignoredMessages = 0, oversized = 0;
        var extras=new OpeningPanelChecks();
        int panels = 0, techLookups = 0, armyLookups = 0, unitLookups = 0, workforceLookups = 0;
        var panelHandler = new InspectionAndMetaToolHandler();
        var spec = TurnToolCatalog.AllSpecs["view_panel"];
        var config = new ArenaMatchConfig();
        var changes = new PlayerChangesReplay();
        foreach(var input in inputs)
        {
            token.ThrowIfCancellationRequested();
            int viewer=input.Seat,turn=input.Turn;
            string gameId=input.Game;
            try
            {
                var view=input.Read();
                var m = view.Meta;
                if (m.EmpireIndex != viewer || m.Turn != turn || m.GameId != gameId)
                    throw new InvalidDataException("Mismatched seat, turn or game");
                // Do not upgrade or relabel archived frames. Count known legacy issues separately.
                bool old = !PlayerViewBoundary.SupportsProtocol(m.BridgeVersion);
                if (old) legacy++;
                else PlayerViewBoundary.Check(view, viewer, gameId, turn);
                if (old && m.WorldSeed is not (null or 0)) legacySeeds++;
                var owned = view.Map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == viewer)
                    .Select(t => t.TerritoryIndex).ToHashSet();
                int hidden = view.Map.ExploredHexTiles.Count(h => !owned.Contains(h.TerritoryIndex) &&
                    LiveMapDatabase.NormalizeHexVisibilityState(h.VisibilityState) != "LiveVisible" &&
                    !string.IsNullOrEmpty(h.DistrictName));
                foggedDistricts += hidden;
                int dropped = view.IncomingTelegrams.Count(t => !DiplomaticMailbox.IsVisible(view, t));
                ignoredMessages += dropped;
                if (!old && (hidden > 0 || dropped > 0)) throw new InvalidDataException("Unexpected player data");

                var palette = EmpireTurnToolSession.PlayerPalette(view,new HashSet<string>(),manual:true,replies:false);
                totals?.Add(turn,viewer,m.IsAlive && m.IsReady==false,palette);
                if (light)
                {
                    counts[viewer]=counts.GetValueOrDefault(viewer)+1;
                    continue;
                }
                var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals,
                    excludedTools: palette.ExcludedToolsWithReason);
                maximum = Math.Max(maximum, prompt.Length);
                if (prompt.Length > PromptBudget.TargetUserPromptChars) oversized++;
                if (!palette.ActiveToolNames.Contains("view_panel") || !palette.ActiveToolNames.Contains("end_turn") ||
                    prompt.Contains("GodOmniscient", StringComparison.Ordinal))
                    throw new InvalidDataException("Player output invariant");
                // Exercise the actual read handler, including JSON argument parsing. No Bridge, model or recorder.
                var ctx = new ToolSessionContext(turn, viewer, config, null!, manuals, null!);
                string Read(string tab, string? target = null)
                {
                    string json = JsonSerializer.Serialize(new { tab, targetId = target ?? "" });
                    var call = new LlmToolCall { Id = "audit", Name = "view_panel", ArgumentsJson = json };
                    var result = panelHandler.ExecuteAsync(ctx, call, spec, TurnToolCatalog.ParseArgumentsToStringMap(
                        "view_panel", json), view, token).GetAwaiter().GetResult();
                    if (!result.Succeeded || result.AuditedActions.Count != 0 ||
                        result.Feedback.StartsWith("Unknown tab", StringComparison.Ordinal) ||
                        result.Feedback.Contains("GodOmniscient", StringComparison.Ordinal))
                        throw new InvalidDataException("Panel routing error");
                    return result.Feedback;
                }
                foreach (var tab in new[] { "empire", "cities", "diplomacy", "cultures", "messages", "military",
                    "research", "religion", "civics", "trade", "economy", "events", "notifications", "deeds", "wonders", "territories" })
                {
                    string rendered = Read(tab);
                    if (tab == "empire") changes.Observe(view, prompt, rendered);
                    panels++;
                }
                if (bank || journey)extras.Check(view,Read);
                foreach (var tech in view.Technology.AllTechnologies.Where(t => !string.IsNullOrWhiteSpace(t.DefinitionName)))
                {
                    string detail = Read("research", tech.DefinitionName);
                    if (!detail.Contains($"definitionName=\"{tech.DefinitionName}\"", StringComparison.Ordinal))
                        throw new InvalidDataException("Technology not retrievable");
                    techLookups++;
                }
                foreach (var a in view.Military.OwnArmies.Where(a => a.OwnerEmpireIndex == viewer && a.ArmyGuid > 0))
                {
                    if (!Read("military", a.ArmyGuid.ToString()).Contains("Retreating=", StringComparison.Ordinal))
                        throw new InvalidDataException("Missing own roster");
                    armyLookups++;
                    // Exercise the same unit selector as the player. Archived data has no async tooltip reply.
                    foreach (var unit in a.Units.Where(u => u.UnitGuid != 0))
                    {
                        string detail = Read("military", $"unit:{unit.UnitGuid}");
                        if (!detail.Contains($"armyId={a.ArmyGuid} ", StringComparison.Ordinal) ||
                            !detail.Contains($"unitId={unit.UnitGuid}`", StringComparison.Ordinal) ||
                            !detail.Contains($"XP={ViewerUnitFacts.Number(unit.Experience)}, Veterancy={ViewerUnitFacts.Number(unit.VeterancyLevel)},", StringComparison.Ordinal) ||
                            !detail.Contains("XPToNextLevel: Unknown", StringComparison.Ordinal))
                            throw new InvalidDataException("Unit does not match current roster");
                        unitLookups++;
                    }
                }
                foreach (var c in view.Settlements.Where(c => c.SettlementGuid > 0 && c.Status == "City"))
                {
                    if (!Read("cities", $"{c.SettlementGuid}:workforce").Contains("Workforce", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Missing workforce detail");
                    if (!Read("cities", $"{c.SettlementGuid}:buyout").Contains("Queued buyouts", StringComparison.Ordinal))
                        throw new InvalidDataException("Missing buyout detail");
                    workforceLookups++;
                }
                _ = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
                counts[viewer] = counts.GetValueOrDefault(viewer) + 1;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Never print the archive, a rejected payload or an empire's message text.
                if (failed++ < 10) Console.Error.WriteLine($"T{turn} E{viewer} {ex.GetType().Name} at {ex.TargetSite?.Name}");
            }
        }
        int good = counts.Values.Sum();
        if (totals!=null)
        {
            Console.WriteLine($"Opening palettes checked={totals.Checked} offered={totals.Available}/{TurnToolCatalog.AllSpecs.Count} rejected={failed}.");
            if (good>0 && failed==0)totals.Write(args[2]);
            if (light)return good>0 && failed==0 ? 0:1;
            Console.WriteLine(extras);
        }
        if (journey) Console.WriteLine(extras);
        Console.WriteLine(changes);
        Console.WriteLine($"Offline render: {good} completed, {failed} failed ({string.Join(", ", counts.Select(kv => $"E{kv.Key}={kv.Value}"))}).");
        Console.WriteLine($"Max prompt chars={maximum}, over budget={oversized}. Legacy frames={legacy}, legacy seeds present={legacySeeds}, non-own fogged district rows={foggedDistricts}, filtered messages={ignoredMessages}.");
        Console.WriteLine($"Panel reads={panels}, individual tech lookups={techLookups}, army lookups={armyLookups}, unit lookups={unitLookups}, workforce and buyout lookups each={workforceLookups}.");
        return good > 0 && failed == 0 && oversized == 0 ? 0 : 1;
    }

    private static IEnumerable<OpeningReplay.Input> MatchInputs(string root)
    {
        using var manifest=JsonDocument.Parse(ManifestFile.ReadText(Path.Combine(root,"match_manifest.json")));
        string? game=manifest.RootElement.GetProperty("GameId").GetString();
        if (string.IsNullOrWhiteSpace(game))throw new InvalidDataException("Missing archive game ID.");
        foreach(string path in Directory.EnumerateFiles(Path.Combine(root,"turns"),"human_view.json.gz",
                    SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var seat=Directory.GetParent(path)!;
            if (!TryIndex(seat.Name,"empire_",out int viewer) || !TryIndex(seat.Parent!.Name,"turn_",out int turn))
                throw new InvalidDataException("Unrecognized player archive layout.");
            yield return new(viewer,turn,game,()=>OpeningReplay.Load(path));
        }
    }

    private static bool TryIndex(string name, string prefix, out int value)
    {
        value = -1;
        return name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), out value) && value >= 0;
    }
}
