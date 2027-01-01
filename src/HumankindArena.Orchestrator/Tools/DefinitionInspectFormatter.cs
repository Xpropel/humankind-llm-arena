using HumankindArena.CliHost;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Request building and fail-closed result formatting for read-only <c>inspect_definition</c>.</summary>
internal static partial class DefinitionInspectFormatter
{
    private const string TruncationBanner =
        "\n...(inspect_definition output truncated to the tool character budget — retry with a lower `maxLines` or inspect a narrower definition; nothing was fabricated)";

    internal static (DefinitionInspectionRequestDto? Request, string? Error, string ErrorCode) BuildInspectionRequest(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view)
    {
        string supported = string.Join("|", DefinitionInspectionCodes.SupportedDefinitionTypes);
        string rawType = (args.GetValueOrDefault("definitionType") ?? string.Empty).Trim();
        string rawName = (args.GetValueOrDefault("definitionName") ?? string.Empty).Trim();
        if (IsCuriosityInspectAttempt(rawType, rawName))
            return (null, BuildCuriosityNotInspectableError(rawName, view), "CuriosityNotInspectable");
        if (rawType.Length==0 && args.Count==1 && args.GetValueOrDefault("definitionName")==rawName &&
            CulturalWonderLookup.Listed(view,rawName))
            return (null,$"ERROR [MissingDefinitionType]: This is a listed cultural wonder. Retry inspect_definition(definitionType=\"constructible\", definitionName=\"{rawName}\"). Check CanClaimNow separately.",
                "MissingDefinitionType");
        if (rawType.Length == 0)
            return (null, $"ERROR [MissingDefinitionType]: `inspect_definition` requires `definitionType` (one of `{supported}`).", "MissingDefinitionType");
        string normalizedType = DefinitionInspectionCodes.NormalizeDefinitionType(rawType);
        if (normalizedType.Length == 0)
            return (null, $"ERROR [InvalidDefinitionType]: unsupported `definitionType=\"{rawType}\"`. Supported v1 values: `{supported}`.", "InvalidDefinitionType");
        if(normalizedType==DefinitionInspectionCodes.DefinitionTypeNaturalWonder && PlayerLookupRecovery.NaturalSiteLabel(view,rawName) is {} site)
            return (null,site,"DefinitionTypeMismatch");
        string definitionName = normalizedType==DefinitionInspectionCodes.DefinitionTypeNaturalWonder
            ? ExploredWonderName.Resolve(view,rawName) : rawName;
        if (definitionName.Length == 0)
            return (null, "ERROR [MissingDefinitionName]: `inspect_definition` requires the exact engine `definitionName` (as shown in your HUD or `view_panel`).", "MissingDefinitionName");
        string choiceName = (args.GetValueOrDefault("choiceName") ?? string.Empty).Trim();
        if (normalizedType == DefinitionInspectionCodes.DefinitionTypeConstructible &&
            definitionName.StartsWith("LegacyTrait_", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(args.GetValueOrDefault("contextCityId")))
            normalizedType = DefinitionInspectionCodes.DefinitionTypeFactionTrait;
        if (string.Equals(normalizedType, DefinitionInspectionCodes.DefinitionTypeResource, StringComparison.Ordinal))
        {
            definitionName = NormalizeResourceDefinitionName(definitionName, view);
            if (definitionName.Length == 0)
                return (null, "ERROR [AmbiguousDefinition] Conflicting resource names. Use one exact engine DefinitionName from view_panel(tab=\"economy\").", "AmbiguousDefinition");
        }
        // Match 6 Patrol #19 (FB#17): For definitionType="civic", accept an engine civic CHOICE DefinitionName
        // passed directly in `definitionName` (e.g. `Civics_Religion04_Choice01` from [L2.6]) and resolve it
        // cleanly to (parent=`Civics_Religion04`, choiceName=`Civics_Religion04_Choice01`) for Bridge v0.6.9.
        else if (string.Equals(normalizedType, DefinitionInspectionCodes.DefinitionTypeCivic, StringComparison.Ordinal))
        {
            string selector = choiceName;
            (definitionName, choiceName) = NormalizeCivicDefinitionAndChoice(definitionName, choiceName, view);
            if (!string.Equals(definitionName, rawName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(choiceName, rawName, StringComparison.OrdinalIgnoreCase))
            {
                return (null,
                    "ERROR [ConflictingCivicChoice]: the choice in `definitionName` differs from `choiceName`. " +
                    "Pass one choice ID alone, or pass the parent civic ID with one `choiceName`.",
                    "ConflictingCivicChoice");
            }
            if (AmbiguousCivicSelection(rawName, selector, definitionName, choiceName, view))
                return (null, "ERROR [AmbiguousCivicChoice]: No unique option. Use the parent civic and one exact engine choice ID from the civics panel.",
                    "AmbiguousCivicChoice");
        }
        // Match 6 Patrol #20 (FB#18): For definitionType="status", strip accidental `GameEffect_` breakdown
        // prefixes and normalize `Status_City_*` <-> `Status_Settlement_*` mismatches against viewer-own active
        // statuses and canonical engine status names (e.g. `Status_City_Procession` -> `Status_Settlement_Procession`).
        else if (string.Equals(normalizedType, DefinitionInspectionCodes.DefinitionTypeStatus, StringComparison.Ordinal))
            definitionName = NormalizeStatusDefinitionName(definitionName, view);
        else if (string.Equals(normalizedType, DefinitionInspectionCodes.DefinitionTypePollution, StringComparison.Ordinal) &&
                 (definitionName.Equals("GlobalPollution", StringComparison.OrdinalIgnoreCase) ||
                  definitionName.Equals("Pollution_Default", StringComparison.OrdinalIgnoreCase) ||
                  definitionName.Equals("current", StringComparison.OrdinalIgnoreCase)))
            definitionName = "default";

        bool live = PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        if (live)
        {
            foreach (var key in new[] { "choiceName", "contextCityId", "contextArmyId", "contextUnitId" })
                if (args.TryGetValue(key, out var supplied) && string.IsNullOrWhiteSpace(supplied))
                    return (null, $"ERROR [EmptyContext] Select a value for {key} or omit it.", "EmptyContext");
            if (choiceName.Length > 0 && !DefinitionInspectionCodes.SupportsChoiceName(normalizedType))
                return (null, "ERROR [ChoiceContext] choiceName applies only to civic, ideology, ideologySection, diplomaticAbility, or agreement cards.", "ChoiceContext");
            if (normalizedType == DefinitionInspectionCodes.DefinitionTypeUnit && args.ContainsKey("contextCityId"))
                return (null, "ERROR [ContextType] For a base unit card omit contextCityId, contextArmyId and contextUnitId. " +
                    "For recruitment check view_panel(tab=\"cities\", targetId=\"<cityId>:units\").", "ContextType");
            if (args.ContainsKey("contextCityId") && normalizedType != DefinitionInspectionCodes.DefinitionTypeConstructible ||
                args.ContainsKey("contextArmyId") && normalizedType != DefinitionInspectionCodes.DefinitionTypeUnit)
                return (null, "ERROR [ContextType] Use contextCityId for construction or contextArmyId for a unit.", "ContextType");
        }

        var request = new DefinitionInspectionRequestDto { DefinitionType = normalizedType, DefinitionName = definitionName };
        if (choiceName.Length > 0) request.ChoiceName = choiceName;

        string contextCityId = (args.GetValueOrDefault("contextCityId") ?? string.Empty).Trim();
        if (contextCityId.Length > 0)
        {
            if (!ulong.TryParse(contextCityId, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cityGuid) || cityGuid == 0UL)
            {
                return (null,
                    $"ERROR [InvalidCityId]: `contextCityId=\"{contextCityId}\"` must be the numeric GUID of one of YOUR cities " +
                    "(e.g. from `view_panel(tab=\"cities\")`).",
                    "InvalidCityId");
            }

            if (view.Settlements.Count(s => s.SettlementGuid == cityGuid) != 1)
            {
                string ownCities = view.Settlements.Count > 0
                    ? string.Join(", ", view.Settlements.Select(s => $"`{s.SettlementGuid}` ({s.Status})"))
                    : "none";
                return (null,
                    $"ERROR [ContextNotOwned]: `contextCityId={cityGuid}` is not one of your own settlements. " +
                    $"Only viewer-owned city GUIDs are accepted (this tool never inspects foreign instances). Own settlements: {ownCities}.",
                    "ContextNotOwned");
            }

            request.ContextCityId = contextCityId;
        }

        int? tileIndex = ToolSessionContext.TryParseOptionalInt(args, "contextTileIndex");
        if (args.ContainsKey("contextTileIndex") && !tileIndex.HasValue)
            return (null, "ERROR [InvalidTileIndex] Supply an integer tile index or omit the field.", "InvalidTileIndex");
        if (tileIndex.HasValue)
        {
            if (tileIndex.Value < 0)
                return (null, "ERROR [InvalidTileIndex]: `contextTileIndex` must be a non-negative integer.", "InvalidTileIndex");
            if (!ToolSessionContext.IsValidWorldCoord(tileIndex.Value % Math.Max(1, view.Meta.WorldWidth),
                    tileIndex.Value / Math.Max(1, view.Meta.WorldWidth), view.Meta))
            {
                return (null,
                    $"ERROR [OutOfBounds]: `contextTileIndex={tileIndex.Value}` is outside the map " +
                    $"({Math.Max(1, view.Meta.WorldWidth)}x{Math.Max(1, view.Meta.WorldHeight)}).",
                    "OutOfBounds");
            }
            if (live)
                return (null, "ERROR [TileContextUnsupported] Use map_city for a site preview. Omit contextTileIndex here.", "TileContextUnsupported");
            request.ContextTileIndex = tileIndex.Value;
        }

        string contextArmyId = (args.GetValueOrDefault("contextArmyId") ?? string.Empty).Trim();
        if (contextArmyId.Length > 0)
        {
            if (!ulong.TryParse(contextArmyId, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong armyGuid) || armyGuid == 0UL)
            {
                return (null,
                    $"ERROR [InvalidArmyId]: `contextArmyId=\"{contextArmyId}\"` must be the numeric GUID of one of YOUR armies.",
                    "InvalidArmyId");
            }
            // Never ask the Bridge to distinguish a foreign army from an unknown GUID.
            if (view.Military?.OwnArmies?.Any(a => a != null && a.ArmyGuid == armyGuid &&
                    BridgeViewerSafetyRules.IsEntityOwnedByViewer(view.Meta.EmpireIndex, a.OwnerEmpireIndex)) != true)
            {
                return (null,
                    "ERROR [ContextNotOwned]: use one of YOUR OWN army IDs from `view_panel(tab=\"military\")` " +
                    "or omit `contextArmyId` to inspect the static unit card.",
                    "ContextNotOwned");
            }
            request.ContextArmyId = contextArmyId;
        }

        string contextUnitId = (args.GetValueOrDefault("contextUnitId") ?? string.Empty).Trim();
        if (contextUnitId.Length > 0)
        {
            if (normalizedType != DefinitionInspectionCodes.DefinitionTypeUnit)
                return (null, "ERROR [InvalidUnitContext]: contextUnitId requires definitionType=unit.", "InvalidUnitContext");
            if (!ulong.TryParse(contextUnitId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong unitGuid) ||
                !ViewerUnitFacts.TryLocate(view, unitGuid, out var stack, out var row) ||
                !string.Equals(row.DefinitionName, definitionName, StringComparison.OrdinalIgnoreCase) ||
                (contextArmyId.Length > 0 && (!ulong.TryParse(contextArmyId, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var suppliedArmy) || suppliedArmy != stack.ArmyGuid)))
                return UnitContextFailure(args, view, definitionName);
            request.ContextArmyId = stack.ArmyGuid.ToString(CultureInfo.InvariantCulture);
            request.ContextUnitId = unitGuid.ToString(CultureInfo.InvariantCulture);
        }

        int? durationTurns = ToolSessionContext.TryParseOptionalInt(args, "durationTurns");
        if (args.ContainsKey("durationTurns") && !durationTurns.HasValue)
            return (null, "ERROR [InvalidDuration] Supply a positive whole number or omit durationTurns.", "InvalidDuration");
        if (durationTurns.HasValue)
        {
            if (durationTurns.Value < 1)
                return (null, "ERROR [InvalidDuration]: `durationTurns` must be >= 1 (omit it to use the engine status definition's default duration).", "InvalidDuration");
            if (live && (normalizedType != DefinitionInspectionCodes.DefinitionTypeStatus || definitionName == TreasuryReading.Effect))
                return (null, "ERROR [InvalidDuration] Only a status with its own duration accepts durationTurns.", "InvalidDuration");
            request.DurationTurns = durationTurns.Value;
        }

        int? maxLines = ToolSessionContext.TryParseOptionalInt(args, "maxLines");
        if (args.ContainsKey("maxLines") && !maxLines.HasValue)
            return (null, "ERROR [InvalidMaxLines]: use a whole number from 1 to 500.", "InvalidMaxLines");
        if (maxLines.HasValue)
        {
            if (maxLines.Value < 1 || maxLines.Value > 500)
                return (null, "ERROR [InvalidMaxLines]: `maxLines` must be within `1..500` (omit it to use the normal page size).", "InvalidMaxLines");
            request.MaxLines = maxLines.Value;
        }

        if (PlayerLookupRecovery.AffinityLabel(request,view) is {} affinity)
            return (null,affinity,"DefinitionTypeMismatch");
        return (request, null, string.Empty);
    }

    /// <summary>Maps a fail-closed <see cref="DefinitionInspectionDto"/> failure to a tool ERROR + next step.</summary>
    private static (string ErrorCode, string Text) FormatFailureCore(DefinitionInspectionDto dto, EmpireCompleteHumanView? view, bool catchUp, DefinitionInspectionRequestDto? request = null)
    {
        string reason = (dto.FailureReason ?? string.Empty).Trim();
        string errorCode;
        string nextSteps;
        switch (reason)
        {
            case DefinitionInspectionCodes.FailureReasonTimedOut:
                return InspectTimeoutFailure(request, dto, view);
            case DefinitionInspectionCodes.FailureReasonDefinitionNotFound:
            case DefinitionInspectionCodes.FailureReasonUnknownDefinition:
                if (IsCuriosityInspectAttempt(dto.DefinitionType, dto.DefinitionName))
                    return ("CuriosityNotInspectable", BuildCuriosityNotInspectableError(dto.DefinitionName, view));
                if ((dto.Message ?? string.Empty).StartsWith("AmbiguousDefinition", StringComparison.Ordinal))
                {
                    errorCode = "AmbiguousDefinition";
                    nextSteps = "multiple live definitions matched; retry with one exact engine DefinitionName listed in DidYouMean above.";
                    break;
                }
                errorCode = "DefinitionNotFound";
                // map_hex labels a river independently from the terrain type. This is guidance only.
                const string riverMiss = "No TerrainTypeDefinition, BiomeDefinition, or natural modifier POI 'TerrainType_River' was found in the loaded game databases.";
                if (!dto.Succeeded && !dto.CacheHit && dto.FailureReason == DefinitionInspectionCodes.FailureReasonDefinitionNotFound &&
                    dto.DefinitionType == DefinitionInspectionCodes.DefinitionTypeTerrain && dto.DefinitionName == "TerrainType_River" &&
                    string.IsNullOrEmpty(dto.ChoiceName) && string.IsNullOrEmpty(dto.ContextCityId) &&
                    string.IsNullOrEmpty(dto.ContextArmyId) && string.IsNullOrEmpty(dto.ContextUnitId) &&
                    (dto.Message == riverMiss || dto.Message?.StartsWith(riverMiss + " Live TerrainType/Biome names: ", StringComparison.Ordinal) == true))
                {
                    nextSteps = "River is a separate map flag. Use map_hex(x, y) on an explored tile to read its base terrain and River flag. " +
                        "Use the base terrain name for a terrain card. The flag alone does not determine movement costs or combat modifiers.";
                    break;
                }
                if (string.Equals(dto.DefinitionType,DefinitionInspectionCodes.DefinitionTypeConstructible,
                        StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(dto.DefinitionName) &&
                    view?.WondersAndProjects?.CompetitiveDeeds?.Any(row=>row!=null &&
                        string.Equals(row.DefinitionName,dto.DefinitionName,StringComparison.Ordinal))==true)
                {
                    nextSteps="this identifier appears in your competitive deeds. Read `view_panel(tab=\"deeds\")` for its current entry.";
                    break;
                }
                if (((catchUp ? CatchUpDirections : RepeatableUnlockHint(dto,view)) is {Length:>0} help ? help : BuildOsmosisEventRuleInspectHint(dto, view)) is {Length:>0} resolvedHelp){nextSteps=resolvedHelp;break;}
                nextSteps = string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeResource, StringComparison.OrdinalIgnoreCase)
                    ? BuildResourceInspectHint(view, isUnsupportedStrategic: false)
                    : string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeStatus, StringComparison.OrdinalIgnoreCase)
                        ? BuildStatusInspectHint(dto.DefinitionName, view)
                    : string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeCivic, StringComparison.OrdinalIgnoreCase)
                        ? "pass the parent Civic DefinitionName (e.g. `Civics_Religion04`) with `choiceName` (e.g. `Civics_Religion04_Choice01`), " +
                          "or pass a civic choice DefinitionName (`Civics_..._Choice01`) directly from `[L2.6]` / `view_panel(tab=\"civics\")`."
                    : string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeFactionTrait, StringComparison.OrdinalIgnoreCase)
                        ? "use the exact engine FactionTrait DefinitionName from `view_panel(tab=\"civics\")`; if the name is a whole " +
                          "civilization (`Civilization_...`), inspect it with `definitionType=faction` instead."
                        : "verify the EXACT engine DefinitionName from your HUD/panels (the engine name, not the localized " +
                          "title); definitions that do not exist in this game build cannot be inspected.";
                nextSteps += BuildVisibleDefinitionHint(dto, view);
                break;
            case DefinitionInspectionCodes.FailureReasonUnknownDefinitionType:
                errorCode = "InvalidDefinitionType";
                nextSteps = "pass one of the supported `definitionType` enum values from the tool schema.";
                break;
            case DefinitionInspectionCodes.FailureReasonChoiceNotFound:
                errorCode = "ChoiceNotFound";
                nextSteps = "pass `choiceName` as the ENGINE choice DefinitionName (e.g. `Civics_Economy04_Choice01`, never the localized " +
                            "HUD title; the names are listed by `view_panel(tab=\"civics\")`); the engine message lists every available " +
                            "choice name for this civic.";
                break;
            case DefinitionInspectionCodes.FailureReasonContextNotOwned:
            case DefinitionInspectionCodes.FailureReasonContextUnderFog:
                errorCode = "ContextNotOwned";
                nextSteps = "`contextCityId`/`contextArmyId` must be one of YOUR OWN settlements/armies; foreign or unknown IDs " +
                            "are rejected (foreign/fogged instances are never exposed). " +
                            "For units, refresh view_panel(tab=\"military\") and check the same unitId, armyId and definition together. " +
                            "Transfers, upgrades or losses can invalidate an earlier selection within a turn.";
                break;
            case DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable:
            case DefinitionInspectionCodes.FailureReasonSandboxUnavailable:
            case DefinitionInspectionCodes.FailureReasonNoViewerContext:
                errorCode = "DefinitionInspectUnavailable";
                nextSteps = "the engine effect mapper / game sandbox is not ready for this request; retry on a later round. " +
                            "This is READ-ONLY: no order was dispatched and no game state changed.";
                break;
            case DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType:
            case DefinitionInspectionCodes.FailureReasonUnsupported:
            case DefinitionInspectionCodes.FailureReasonHumanizerOnly:
                errorCode = "DefinitionInspectUnsupported";
                nextSteps = BuildUnsupportedInspectHint(dto, view);
                break;
            case DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed:
                errorCode = "DefinitionInspectEngineError";
                nextSteps = "the engine evaluation threw while resolving this definition; retry on a later round and report the " +
                            "exact `definitionType`/`definitionName` with `send_feedback(type=\"order_rejection\")` if it recurs.";
                break;
            default:
                errorCode = "DefinitionInspectFailed";
                nextSteps = "verify the definition type/name with `view_panel`, then retry; nothing was fabricated on failure.";
                break;
        }

        var sb = new StringBuilder(512);
        sb.AppendLine($"ERROR [{errorCode}]: `inspect_definition` failed (reason=`{(reason.Length == 0 ? "Unknown" : reason)}`, Succeeded=false).");
        sb.AppendLine($"- Type=`{dto.DefinitionType}` | Name=`{dto.DefinitionName}`" +
                      (string.IsNullOrWhiteSpace(dto.ChoiceName) ? string.Empty : $" | Choice=`{dto.ChoiceName}`"));
        // Older plugins could include private ownership information in context errors.
        if (errorCode != "ContextNotOwned" && !string.IsNullOrWhiteSpace(dto.Message))
            sb.AppendLine($"- Engine message: {dto.Message.Trim()}");
        sb.AppendLine("- READ-ONLY: no order was dispatched, no game state changed and no effect lines were fabricated.");
        sb.AppendLine($"- Next steps: {nextSteps}");
        return (errorCode, Cap(sb.ToString().TrimEnd()));
    }

    /// <summary>
    /// Match 6 Patrol #19 (FB#17): Resolves civic choice DefinitionNames passed directly in <c>definitionName</c>
    /// (e.g. <c>Civics_Religion04_Choice01</c> -&gt; parent <c>Civics_Religion04</c> + choice <c>Civics_Religion04_Choice01</c>)
    /// via live <c>view.CultureAndCivics.Civics</c> lookup first (supporting non-standard choice names and choice indices),
    /// then deterministic <c>^(.+)_Choice\d+$</c> fallback for unlisted/static civics.
    /// </summary>
    internal static (string ParentCivicName, string ResolvedChoiceName) NormalizeCivicDefinitionAndChoice(
        string rawDefinitionName,
        string rawChoiceName,
        EmpireCompleteHumanView? view)
    {
        string def = (rawDefinitionName ?? string.Empty).Trim();
        string choice = (rawChoiceName ?? string.Empty).Trim();
        if (def.Length == 0)
            return (def, choice);

        var civics = view?.CultureAndCivics?.Civics;
        if (civics != null && civics.Count > 0)
        {
            // 1. Direct parent civic match: normalize optional numeric ChoiceIndex or localized choice title to engine choice Name
            var parentMatch = civics.FirstOrDefault(c =>
                c != null && !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                string.Equals(c.DefinitionName, def, StringComparison.OrdinalIgnoreCase));
            if (parentMatch != null)
            {
                if (choice.Length > 0 && parentMatch.Choices != null && parentMatch.Choices.Count > 0)
                {
                    var exactCh = parentMatch.Choices.FirstOrDefault(ch =>
                        ch != null && string.Equals(ch.Name, choice, StringComparison.OrdinalIgnoreCase));
                    if (exactCh != null)
                        return (parentMatch.DefinitionName, exactCh.Name);
                    if (int.TryParse(choice, NumberStyles.Integer, CultureInfo.InvariantCulture, out int chIdx))
                    {
                        var byIdx = parentMatch.Choices.FirstOrDefault(ch => ch != null && ch.ChoiceIndex == chIdx);
                        if (byIdx != null && !string.IsNullOrWhiteSpace(byIdx.Name))
                            return (parentMatch.DefinitionName, byIdx.Name);
                    }
                    var byTitle = parentMatch.Choices.FirstOrDefault(ch =>
                        ch != null && !string.IsNullOrWhiteSpace(ch.LocalizedName) &&
                        string.Equals(ch.LocalizedName.Trim(), choice, StringComparison.OrdinalIgnoreCase));
                    if (byTitle != null && !string.IsNullOrWhiteSpace(byTitle.Name))
                        return (parentMatch.DefinitionName, byTitle.Name);
                }
                return (parentMatch.DefinitionName, choice);
            }

            // 2. Choice DefinitionName passed directly as definitionName (including non-_ChoiceNN engine names)
            foreach (var c in civics)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.DefinitionName)) continue;
                var chMatch = c.Choices?.FirstOrDefault(ch =>
                    ch != null && !string.IsNullOrWhiteSpace(ch.Name) &&
                    string.Equals(ch.Name, def, StringComparison.OrdinalIgnoreCase));
                if (chMatch != null)
                {
                    string resolvedChoice = choice.Length == 0 ||
                                            string.Equals(choice, def, StringComparison.OrdinalIgnoreCase)
                        ? chMatch.Name
                        : choice;
                    return (c.DefinitionName, resolvedChoice);
                }
                if (!string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                    string.Equals(c.ActiveChoiceName, def, StringComparison.OrdinalIgnoreCase))
                {
                    string resolvedChoice = choice.Length == 0 ||
                                            string.Equals(choice, def, StringComparison.OrdinalIgnoreCase)
                        ? c.ActiveChoiceName
                        : choice;
                    return (c.DefinitionName, resolvedChoice);
                }
            }
        }

        // 3. Deterministic engine naming fallback (`Civics_Religion04_Choice01` -> parent `Civics_Religion04`, choice `Civics_Religion04_Choice01`)
        var suffixMatch = Regex.Match(def, @"^(.+?)_Choice\d+$", RegexOptions.IgnoreCase);
        if (suffixMatch.Success)
        {
            string parent = suffixMatch.Groups[1].Value;
            string resolvedChoice = choice.Length == 0 ||
                                    string.Equals(choice, def, StringComparison.OrdinalIgnoreCase)
                ? def
                : choice;
            return (parent, resolvedChoice);
        }

        return (def, choice);
    }

    // A localized title can identify several different options. A bridge echo of the
    // first option can still leave the original player selection ambiguous.
    private static bool AmbiguousCivicSelection(string raw, string selector, string parent, string child,
        EmpireCompleteHumanView? view)
    {
        static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (view?.CultureAndCivics?.Civics is not { Count: > 0 } all) return false;
        bool byParent = Same(raw, parent);
        if (!byParent && all.Count(c => c != null && !string.IsNullOrWhiteSpace(c.DefinitionName) &&
            (Same(c.ActiveChoiceName, raw) || c.Choices?.Any(x => x != null && Same(x.Name, raw)) == true)) > 1) return true;

        var matches = all.Where(c => c != null && Same(c.DefinitionName, parent)).Take(2).ToArray();
        if (matches.Length != 1) return matches.Length > 1;
        if (matches[0].Choices is not { Count: > 0 } rows) return false;
        if (child.Length == 0)
            return rows.Any(x => x == null || x.ChoiceIndex < 0 || string.IsNullOrWhiteSpace(x.Name)) ||
                rows.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Count ||
                rows.Select(x => x.ChoiceIndex).Distinct().Count() != rows.Count;
        if (rows.Count(x => x != null && Same(x.Name, child)) > 1) return true;
        if (!byParent || rows.Any(x => x != null && Same(x.Name, selector))) return false;
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            return index < 0 || rows.Where(x => x != null && x.ChoiceIndex == index).Take(2).ToArray() is not [var item] ||
                string.IsNullOrWhiteSpace(item.Name) || !Same(item.Name, child);
        return rows.Count(x => x != null && Same(x.LocalizedName?.Trim(), selector)) > 1;
    }

    // Offline unit-test fallback only; live Bridge resolves all status domains & display titles dynamically against IDatabase<StatusDefinition>.
    private static readonly Dictionary<string, string> OfflineStatusSwapFallback = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Status_City_Procession"] = "Status_Settlement_Procession",
        ["Status_Settlement_Defiant"] = "Status_City_Defiant"
    };

    private static bool MatchesViewerLateWar(EmpireCompleteHumanView? view) =>
        view?.LateWarTelemetry != null &&
        (!view.LateWarTelemetry.ViewerEmpireIndex.HasValue || view.Meta == null || view.Meta.EmpireIndex < 0 ||
         view.LateWarTelemetry.ViewerEmpireIndex.Value == view.Meta.EmpireIndex);

    private static string CompactStatusToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>
    /// Strips accidental <c>GameEffect_Status_*</c> breakdown keys and resolves viewer-own settlement/army/unit/district
    /// status swaps and localized display titles (zero FoW leak). Unmatched names pass through to the Bridge, which
    /// resolves all domains and display titles dynamically against the live <c>IDatabase&lt;StatusDefinition&gt;</c>.
    /// </summary>
    internal static string NormalizeStatusDefinitionName(string rawName, EmpireCompleteHumanView? view)
    {
        string trimmed = (rawName ?? string.Empty).Trim();
        if (trimmed.Length == 0) return string.Empty;
        if (trimmed.StartsWith("GameEffect_Status_", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["GameEffect_".Length..];

        var candidates = new List<(string Def, string Loc)>(12);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddCandidate(string? defName, string? locName = null)
        {
            string d = (defName ?? string.Empty).Trim();
            if (d.Length > 0 && seen.Add(d)) candidates.Add((d, (locName ?? string.Empty).Trim()));
        }
        if (view?.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s == null) continue;
                if (s.ActiveStatuses != null) foreach (var st in s.ActiveStatuses) AddCandidate(st?.DefinitionName, st?.LocalizedName);
                AddCandidate(s.ProcessionAction?.StatusDefinitionName); AddCandidate(s.InquisitionAction?.StatusDefinitionName);
                AddCandidate(s.BanishAction?.StatusDefinitionName); AddCandidate(s.SacrificeAction?.StatusDefinitionName);
            }
        }
        if (MatchesViewerLateWar(view) && view!.LateWarTelemetry!.OwnArmyStatuses != null)
            foreach (var row in view.LateWarTelemetry.OwnArmyStatuses)
                if (row?.Statuses != null) foreach (var st in row.Statuses) AddCandidate(st?.DefinitionName, st?.LocalizedName);

        foreach (var c in candidates) if (string.Equals(c.Def, trimmed, StringComparison.OrdinalIgnoreCase)) return c.Def;
        if (trimmed.StartsWith("Status_City_", StringComparison.OrdinalIgnoreCase))
        {
            string swapped = "Status_Settlement_" + trimmed["Status_City_".Length..];
            foreach (var c in candidates) if (string.Equals(c.Def, swapped, StringComparison.OrdinalIgnoreCase)) return c.Def;
        }
        else if (trimmed.StartsWith("Status_Settlement_", StringComparison.OrdinalIgnoreCase))
        {
            string swapped = "Status_City_" + trimmed["Status_Settlement_".Length..];
            foreach (var c in candidates) if (string.Equals(c.Def, swapped, StringComparison.OrdinalIgnoreCase)) return c.Def;
        }

        bool hasExplicitStatusDomain = trimmed.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) && trimmed.IndexOf('_', 7) > 7;
        if (!hasExplicitStatusDomain)
        {
            string bare = trimmed.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) ? trimmed["Status_".Length..] : trimmed;
            string trimmedCompact = CompactStatusToken(trimmed), bareCompact = CompactStatusToken(bare);
            var matched = new List<string>(2);
            foreach (var c in candidates)
            {
                if ((bare.Length > 0 && c.Def.EndsWith("_" + bare, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Loc.Length > 0 && (string.Equals(c.Loc, trimmed, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(c.Loc, bare, StringComparison.OrdinalIgnoreCase) ||
                     (CompactStatusToken(c.Loc) is { Length: > 0 } lc && (lc == trimmedCompact || (bareCompact.Length > 0 && lc == bareCompact))))))
                    matched.Add(c.Def);
            }
            if (matched.Count == 1) return matched[0];
            if (matched.Count > 1) return trimmed;
        }
        return OfflineStatusSwapFallback.TryGetValue(trimmed, out string? offlineMapped) ? offlineMapped : trimmed;
    }
    // Suggest recorded IDs only. A spelling resemblance must never silently change the effect card.
    private static string BuildVisibleDefinitionHint(DefinitionInspectionDto dto, EmpireCompleteHumanView? view)
    {
        string name = dto.DefinitionName?.Trim() ?? "";
        if (view == null || name.Length == 0) return "";
        if (dto.DefinitionType == DefinitionInspectionCodes.DefinitionTypeFactionTrait &&
            name.StartsWith("Trait_", StringComparison.OrdinalIgnoreCase))
        {
            var culture = view.EraAndCulture?.NextEraCultureOptions?.FirstOrDefault(c => c != null &&
                string.Equals(c.FactionName, "Civilization_" + name["Trait_".Length..], StringComparison.OrdinalIgnoreCase));
            return culture == null ? "" : $" Your culture panel lists `definitionType=faction`, `definitionName={culture.FactionName}`.";
        }

        bool unit = dto.DefinitionType == DefinitionInspectionCodes.DefinitionTypeUnit;
        if (!unit && dto.DefinitionType != DefinitionInspectionCodes.DefinitionTypeConstructible) return "";
        string hint = unit ? " Omit `contextArmyId` to inspect a unit your army does not currently contain." : "";
        var visibleIds = (view.Settlements ?? new()).Where(s => s?.AvailableConstructions != null)
            .SelectMany(s => s.AvailableConstructions)
            .Where(c => c != null && !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                string.Equals(c.Category, "Unit", StringComparison.OrdinalIgnoreCase) == unit &&
                (string.Equals(c.DefinitionName, name + "s", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith(c.DefinitionName + "_", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(c.LocalizedName, name, StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        return visibleIds.Count == 0 ? hint : hint + $" Similar IDs from your build menu: `{string.Join("`, `", visibleIds)}`.";
    }

    private static string BuildStatusInspectHint(string? requestedName, EmpireCompleteHumanView? view)
    {
        string req = (requestedName ?? string.Empty).Trim();
        string reqTail = req.Contains('_', StringComparison.Ordinal) ? req[(req.LastIndexOf('_') + 1)..] : req;
        var ownSettlementStatuses = (view?.Settlements ?? new List<SettlementCompleteState>())
            .Where(s => s?.ActiveStatuses != null).SelectMany(s => s.ActiveStatuses)
            .Select(st => (st?.DefinitionName ?? string.Empty).Trim()).Where(d => d.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(d => reqTail.Length >= 3 && d.Contains(reqTail, StringComparison.OrdinalIgnoreCase))
            .ThenBy(d => d, StringComparer.OrdinalIgnoreCase).Take(6).ToList();
        var ownEntityStatuses = (MatchesViewerLateWar(view) ? view!.LateWarTelemetry!.OwnArmyStatuses : null)?
            .Where(r => r?.Statuses != null).SelectMany(r => r.Statuses)
            .Where(st => !string.IsNullOrWhiteSpace(st?.DefinitionName))
            .GroupBy(st => st!.DefinitionName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Def: g.Key, Loc: (g.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x?.LocalizedName))?.LocalizedName ?? string.Empty).Trim()))
            .OrderByDescending(x => reqTail.Length >= 3 && (x.Def.Contains(reqTail, StringComparison.OrdinalIgnoreCase) || x.Loc.Contains(reqTail, StringComparison.OrdinalIgnoreCase)))
            .ThenBy(x => x.Def, StringComparer.OrdinalIgnoreCase).Take(6)
            .Select(x => x.Loc.Length > 0 && !string.Equals(x.Loc, x.Def, StringComparison.OrdinalIgnoreCase) ? $"`{x.Def}` ({x.Loc})" : $"`{x.Def}`")
            .ToList() ?? new List<string>();
        string ownSettPart = ownSettlementStatuses.Count > 0 ? $" Active status DefinitionNames on your own settlements: {string.Join(", ", ownSettlementStatuses.Select(d => $"`{d}`"))}." : string.Empty;
        string ownEntPart = ownEntityStatuses.Count > 0 ? $" Active status DefinitionNames on your own armies/units/districts: {string.Join(", ", ownEntityStatuses)}." : string.Empty;
        return "use an exact engine status `DefinitionName` or localized HUD title (HUMANKIND stores all entity domains in `StatusDefinition`: `Status_City_*`, `Status_Settlement_*`, `Status_Unit_*`, `Status_UnitCollection_*`, `Status_District_*`, `Status_Territory_*`, `Status_Empire_*`; omit any `GameEffect_` breakdown prefix)." + ownSettPart + ownEntPart;
    }

    // Empty means conflicting claims. Do not send a raw alias for a second interpretation.
    internal static string NormalizeResourceDefinitionName(string rawName, EmpireCompleteHumanView? view) =>
        DefinitionInspectionSession.ResourceBinding(rawName, view) ?? (rawName ?? string.Empty).Trim();

    private static string BuildUnsupportedInspectHint(DefinitionInspectionDto dto, EmpireCompleteHumanView? view)
    {
        string message = dto.Message ?? string.Empty;
        if (message.Contains("contextTileIndex", StringComparison.OrdinalIgnoreCase))
            return "`inspect_definition` does not evaluate tile INSTANCE context. For district/wonder placement breakdown use `map_city` on that tile (or `battle_preview` for battles); remove `contextTileIndex` and retry the static card.";
        if (message.Contains("contextCityId", StringComparison.OrdinalIgnoreCase) || message.Contains("contextArmyId", StringComparison.OrdinalIgnoreCase))
            return "context parameters are type-specific: `contextCityId` only for definitionType=constructible, `contextArmyId` only for definitionType=unit (your own army's unit instance). Remove the context and retry the static card.";
        if (message.Contains("Participation", StringComparison.OrdinalIgnoreCase))
            return "this is an empire-wide-construction participation card: inspect the parent wonder / holy site DefinitionName instead (its effects are the ones applied to participants).";
        if (message.Contains("Narrative", StringComparison.OrdinalIgnoreCase))
            return "narrative-event-choice effects need the live event instance variables and are not inspectable as a static definition; rely on the event prompt (its Effects lines are extracted) for this choice.";
        return string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeResource, StringComparison.OrdinalIgnoreCase)
            ? BuildResourceInspectHint(view, isUnsupportedStrategic: true)
            : "this definition has no exact engine evaluation path in the current Bridge version; rely on the human-UI panel " +
              "text (`view_panel`) for this one and use `inspect_definition` for engine-evaluated types instead.";
    }

    private static bool IsCuriosityInspectAttempt(string? rawType, string? definitionName)
    {
        string t = (rawType ?? string.Empty).Trim();
        string n = (definitionName ?? string.Empty).Trim();
        return t.Equals("curiosity", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("collectible", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Curiosity_", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Collectible_", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildCuriosityNotInspectableError(string? definitionName, EmpireCompleteHumanView? view)
    {
        string name = (definitionName ?? string.Empty).Trim();
        string nameClause = name.Length > 0 ? $" (`{name}`)" : string.Empty;
        var sb = new StringBuilder(640);
        sb.AppendLine($"ERROR [CuriosityNotInspectable]: Curiosity/Collectible definitions{nameClause} are intentionally NOT inspectable via `inspect_definition`.");
        sb.AppendLine("- Use `map_pins(type=\"curiosities\")` for currently visible pins. The `LootTable` and exact rewards are hidden until collection.");
        sb.AppendLine("- A pin's availability is for your empire. Check terrain access and unit abilities such as `CollectIntel` separately.");
        if (view?.Map?.VisibleCollectibles != null && name.Length > 0)
        {
            var matchingPins = view.Map.VisibleCollectibles
                .Where(c => c != null && c.IsVisible && !c.IsCollected &&
                            (string.Equals(c.DefinitionName, name, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(c.CollectibleType, name, StringComparison.OrdinalIgnoreCase)))
                .Take(4)
                .ToList();
            if (matchingPins.Count > 0)
            {
                var hexMap = view.Map.ExploredHexTiles != null && view.Map.ExploredHexTiles.Count > 0
                    ? HumankindArena.CliHost.LiveMapDatabase.BuildHexLookup(view)
                    : null;
                var pinNotes = matchingPins.Select(c =>
                {
                    string vis = c.DetectedThroughFog ? "GLOWING_THROUGH_FOG" : "Visible";
                    string terrainTag = string.Empty;
                    if (hexMap != null && hexMap.TryGetValue(c.TileIndex, out var hx) &&
                        hx.Column == c.Column && hx.Row == c.Row &&
                        hx.VisibilityState is "ExploredFogged" or "LiveVisible" or "Visible" or "Detected")
                    {
                        string tClean = string.IsNullOrWhiteSpace(hx.TerrainType)
                            ? (hx.IsWater ? "Water" : "Land")
                            : hx.TerrainType.Replace("TerrainType_", string.Empty, StringComparison.OrdinalIgnoreCase);
                        terrainTag = $"Terr#{hx.TerritoryIndex}, {(hx.IsWater ? "Water" : "Land")}: {tClean}, ";
                    }
                    return $"({c.Column},{c.Row}) [{terrainTag}{vis}] AvailableToCollect={c.IsAvailableToCollect}";
                });
                sb.AppendLine($"- **Already-Visible Map Pin(s) for `{name}`**: {string.Join("; ", pinNotes)} (use `map_route` to plan an army path onto the hex).");
            }
        }
        sb.AppendLine("- READ-ONLY: no order was dispatched and no hidden reward data was fabricated.");
        return Cap(sb.ToString().TrimEnd());
    }

    private static string BuildResourceInspectHint(EmpireCompleteHumanView? view, bool isUnsupportedStrategic)
    {
        bool legacyLuxuryOnly = isUnsupportedStrategic && view != null && !PlayerViewBoundary.SupportsLiveOrders(view.Meta?.BridgeVersion);
        var eligible = (view?.Economy?.Resources ?? new List<EmpireResourceStateDto>())
            .Where(r => DefinitionInspectionSession.ResourceVisible(view, r) && (!legacyLuxuryOnly || !r.IsStrategic))
            .ToList();
        var strategics = eligible.Where(r => r.IsStrategic).ToList();
        var luxuries = eligible.Where(r => !r.IsStrategic).ToList();
        int stratQuota = Math.Min(strategics.Count, Math.Max(4, 8 - luxuries.Count));
        var revealed = strategics.Take(stratQuota)
            .Concat(luxuries.Take(Math.Min(luxuries.Count, 8 - stratQuota)))
            .Select(r => string.IsNullOrWhiteSpace(r.LocalizedName) ? $"`{r.Name}`" : $"`{r.Name}` ({r.LocalizedName})")
            .ToList();
        string examples = revealed.Count > 0
            ? (legacyLuxuryOnly
                ? $" Revealed Luxury IDs in your game: {string.Join(", ", revealed)}."
                : $" Revealed resource IDs in your game: {string.Join(", ", revealed)}.")
            : " Inspect revealed Luxury/Strategic resource IDs via `view_panel(tab=\"economy\")`.";
        if (legacyLuxuryOnly)
            return "this legacy Bridge build only inspects **Luxury** resources via `definitionType=\"resource\"`; Strategic resources (`Strategic01`..`Strategic08`) unlock Units/Districts rather than carrying per-copy Luxury yield bonuses." + examples;
        return "`definitionType=\"resource\"` inspects both Luxury and Strategic resources from the loaded game databases; use the exact engine resource DefinitionName shown in `view_panel(tab=\"economy\")`." + examples;
    }

    // NativeUnitCard also sends simple text for old clients. Keep its position and
    // multiplicity, filling gaps from structured values. City gain labels are an
    // old text-only echo of the native rows, with no amounts.
    internal static List<string> SimpleLines(DefinitionEffectGroupDto group, bool clip = false)
    {
        var raw = new List<string>(group.SimpleEffectLines ?? new());
        var gains = group.CityGains;
        if (gains is { Count: > 0 })
        {
            if (raw.SequenceEqual(gains.Select(g => g.Label))) raw.Clear();
            foreach (var gain in gains) raw.Add(EnginePanelInspector.FormatNativeLine(gain));
        }
        var existing = raw.ToHashSet(StringComparer.Ordinal);
        var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string s in raw) { string cl = CleanMarkup(s); int c = cl.IndexOf(':'); if (c > 0) existingKeys.Add(cl[..c].Trim()); }
        foreach (var (key, value) in group.NumericValues ?? new())
        {
            string k = key?.Trim() ?? string.Empty, line = key + ": " + (value?.ToString(CultureInfo.InvariantCulture) ?? "Unknown");
            if (!existing.Contains(line) && (k.Length == 0 || !existingKeys.Contains(k))) { raw.Add(line); if (k.Length > 0) existingKeys.Add(k); }
        }
        foreach (var (key, flag) in group.BooleanValues ?? new())
        {
            string k = key?.Trim() ?? string.Empty, line = key + ": " + (flag ? "true" : "false");
            if (!existing.Contains(line) && (k.Length == 0 || !existingKeys.Contains(k))) { raw.Add(line); if (k.Length > 0) existingKeys.Add(k); }
        }
        return CleanLines(raw, clip);
    }

    private static HashSet<string> BuildStructuredCardLineSet(DefinitionEffectGroupDto group, bool clip)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddCardLine(string rawLine)
        {
            string line = CleanMarkup(rawLine);
            if (clip && line.Length > DefinitionInspectionCodes.MaxLineChars) line = line[..(DefinitionInspectionCodes.MaxLineChars - 3)] + "...";
            if (line.Length > 0) set.Add(line);
        }
        if (group.NumericValues != null) foreach (var (key, value) in group.NumericValues) AddCardLine(key + ": " + (value?.ToString(CultureInfo.InvariantCulture) ?? "Unknown"));
        if (group.BooleanValues != null) foreach (var (key, flag) in group.BooleanValues) AddCardLine(key + ": " + (flag ? "true" : "false"));
        return set;
    }

    private static List<string> DeduplicateCardEchoes(List<string> effects, HashSet<string> cardLines, bool unconditional)
    {
        if (!unconditional || effects.Count == 0 || cardLines.Count == 0)
            return effects;
        var filtered = new List<string>(effects.Count);
        foreach (string line in effects)
            if (!cardLines.Contains(line))
                filtered.Add(line);
        return filtered;
    }

    /// <summary>Renders a successful viewer-scoped inspection. Player output is paged by the caller.</summary>
    internal static string FormatResult(DefinitionInspectionDto dto, EmpireCompleteHumanView view, bool includeDiagnostics = true, bool comparison = false, int? requestedDuration = null)
    {
        var sb = new StringBuilder(2048);
        string type = string.IsNullOrWhiteSpace(dto.DefinitionType) ? "unknown" : dto.DefinitionType;
        string name = string.IsNullOrWhiteSpace(dto.DefinitionName) ? "unknown" : dto.DefinitionName;
        string source = string.IsNullOrWhiteSpace(dto.Source) ? "Unknown" : dto.Source;
        string cache = string.IsNullOrWhiteSpace(dto.CacheStatus)
            ? (dto.CacheHit ? "hit" : "not-reported")
            : dto.CacheStatus;

        if (!comparison)
        {
            sb.AppendLine(includeDiagnostics
                ? "## Definition Inspection (READ-ONLY, static definition data — no order dispatched)"
                : "## Definition Inspection (READ-ONLY, no order dispatched)");
            sb.Append($"- Type=`{type}` | Definition=`{name}`");
            if (!string.IsNullOrWhiteSpace(dto.ChoiceName))
                sb.Append($" | Choice=`{dto.ChoiceName}`");
            if (CivicInspectionLabel.Describe(dto,view) is {Length:>0} option)
                sb.Append(option);
            else if (!string.IsNullOrWhiteSpace(dto.LocalizedName) &&
                !dto.LocalizedName.Equals(dto.DefinitionName, StringComparison.OrdinalIgnoreCase))
                sb.Append($" | Localized=`{dto.LocalizedName}`");
            sb.AppendLine();
            sb.Append($"- Viewer=E{(dto.ViewerEmpireIndex >= 0 ? dto.ViewerEmpireIndex : view.Meta.EmpireIndex)} | Turn={dto.Turn} | ");
        }
        sb.Append($"Source=`{source}`");
        if (includeDiagnostics)
            sb.Append($" | Cache=`{cache}`");
        if (includeDiagnostics && dto.ElapsedMs >= 0)
            sb.Append($" | Elapsed={dto.ElapsedMs}ms");
        if (dto.TotalLineCount >= 0)
            sb.Append($" | Lines={dto.TotalLineCount}");
        sb.AppendLine();

        AppendDefinitionContextNotes(sb, dto, view);

        if (!string.IsNullOrEmpty(dto.ContextUnitId))
        {
            sb.AppendLine($"- Own armyId=`{dto.ContextArmyId}` | unitId=`{dto.ContextUnitId}`");
            if (dto.Groups?.Any(g => g?.NumericValues?.ContainsKey("XPToNextLevel") == true ||
                g?.SimpleEffectLines?.Any(l => l?.StartsWith("XPToNextLevel:", StringComparison.Ordinal) == true) == true) != true)
            {
                var cards = dto.Groups?.Where(g => g?.Context == "Veterancy").ToList();
                var remaining = cards?.Count == 1 ? ViewerUnitFacts.ExperienceRemaining(cards[0]) : "Unknown";
                sb.AppendLine($"- XPToNextLevel: {remaining} (from own live thresholds)");
            }
        }

        int? evaluated = dto.EffectiveDurationTurns;
        float? speed = dto.GameSpeedMultiplier;
        if (evaluated is >= 0)
        {
            string duration = evaluated switch
            {
                int.MaxValue => "Forever",
                0 => "0 (engine value, finite duration unconfirmed)",
                _ => evaluated.Value.ToString(CultureInfo.InvariantCulture) + " turn(s)"
            };
            string multiplier = speed is > 0f && float.IsFinite(speed.Value)
                ? "x" + speed.Value.ToString("R", CultureInfo.InvariantCulture) : "unknown";
            if (requestedDuration is > 0)
                sb.AppendLine($"- Duration preview: {duration} (durationTurns supplied by you, no speed scaling).");
            else
                sb.AppendLine($"- Effective duration: {duration} (game-speed multiplier {multiplier}).");
        }
        else if (type == DefinitionInspectionCodes.DefinitionTypeStatus)
            sb.AppendLine("- Effective duration unavailable.");
        var sourceWarnings = CleanLines(dto.SourceWarnings, includeDiagnostics);
        if (sourceWarnings.Count > 0)
            sb.AppendLine($"- Source warnings: {string.Join("; ", sourceWarnings)}");

        if (string.Equals(dto.Source, DefinitionInspectionCodes.SourceHumanizer, StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("- DEGRADED SOURCE: `Humanizer` — this text is heuristically derived, NOT an exact engine effect " +
                          "evaluation. Do not treat it as authoritative numbers.");
        }

        var groups = dto.Groups ?? new List<DefinitionEffectGroupDto>();
        int emittedGroups = 0;
        var unitCardLines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool isUnitCard = string.Equals(type, DefinitionInspectionCodes.DefinitionTypeUnit, StringComparison.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (group == null) continue;
            if (includeDiagnostics && emittedGroups >= DefinitionInspectionCodes.MaxGroups)
            {
                sb.AppendLine($"- ... additional effect groups omitted ({groups.Count - emittedGroups} more; group limit " +
                              $"{DefinitionInspectionCodes.MaxGroups}).");
                break;
            }

            bool unconditional = group.ConditionIndex == -1 && string.IsNullOrWhiteSpace(group.ConditionHeader);
            var simple = SimpleLines(group, includeDiagnostics);
            var structuredCardLines = BuildStructuredCardLineSet(group, includeDiagnostics);
            foreach (string line in structuredCardLines) unitCardLines.Add(line);
            var effects = DeduplicateCardEchoes(CleanLines(group.EffectLines, includeDiagnostics),
                structuredCardLines.Count > 0 ? structuredCardLines : (isUnitCard ? unitCardLines : structuredCardLines),
                unconditional);
            var costMods = CleanLines(group.CostModifierLines, includeDiagnostics);
            var requirements = CleanLines(group.Requirements, includeDiagnostics);
            var notes = CleanLines(group.Notes, includeDiagnostics);
            if (dto.DefinitionType == DefinitionInspectionCodes.DefinitionTypeAgreement && group.Context == "DiplomaticAbility")
                notes = notes.Distinct(StringComparer.Ordinal).ToList();
            string context = string.IsNullOrWhiteSpace(group.Context) ? "Definition" : group.Context.Trim();
            string label = string.IsNullOrWhiteSpace(group.Label) ? string.Empty : $" — {group.Label.Trim()}";

            sb.AppendLine();
            sb.AppendLine($"### [{emittedGroups + 1}] {context}{label}");
            if (includeDiagnostics && !string.IsNullOrWhiteSpace(group.EngineSource))
                sb.AppendLine($"- Engine source: `{group.EngineSource.Trim()}`");
            if (group.ConditionIndex != -1 || !string.IsNullOrWhiteSpace(group.ConditionHeader))
            {
                string condition = string.IsNullOrWhiteSpace(group.ConditionHeader)
                    ? "(unresolved condition)"
                    : CleanMarkup(group.ConditionHeader);
                sb.AppendLine($"- Condition: {condition} (index={group.ConditionIndex?.ToString() ?? "unknown"})");
            }

            bool isUnitStatsGroup = string.Equals(context, "UnitStats", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(context, "EmblematicUnit", StringComparison.OrdinalIgnoreCase);
            bool isUnitInstanceGroup = string.Equals(context, "UnitInstance", StringComparison.OrdinalIgnoreCase);
            bool isUnitDescriptorGroup = isUnitCard && string.Equals(context, "Descriptors", StringComparison.OrdinalIgnoreCase);
            string simpleHeading = isUnitStatsGroup ? "Base UnitStats"
                : isUnitInstanceGroup ? "Own Unit Instance Stats"
                : isUnitDescriptorGroup ? "Additional Descriptor Modifiers (simple)"
                : "Effects (simple)";
            string effectsHeading = (isUnitStatsGroup || isUnitInstanceGroup || isUnitDescriptorGroup)
                ? "Additional Descriptor Modifiers"
                : "Effects (conditional/structured)";

            bool anyLine = AppendGroupLines(sb, simpleHeading, simple) |
                           AppendGroupLines(sb, effectsHeading, effects) |
                           AppendGroupLines(sb, "Cost modifiers", costMods) |
                           AppendGroupLines(sb, "Requirements", requirements) |
                           AppendGroupLines(sb, "Notes", notes);
            if (!anyLine)
                sb.AppendLine("- (no effect lines reported for this group)");
            emittedGroups++;
        }

        if (emittedGroups == 0)
            sb.AppendLine("- No effect groups were returned (see Warnings; this definition may genuinely have no effect lines).");

        var definitionRequirements = CleanLines(dto.Requirements, includeDiagnostics);
        if (definitionRequirements.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Requirements / Unlocks");
            foreach (var line in definitionRequirements)
                sb.AppendLine($"- {line}");
        }

        var warnings = CleanLines(dto.Warnings, includeDiagnostics);
        if (warnings.Count > 0)
            sb.AppendLine($"- Warnings: {string.Join("; ", warnings)}");

        if (dto.Truncated)
        {
            string capInfo = dto.MaxLinesApplied >= 0
                ? $" (MaxLinesApplied={dto.MaxLinesApplied}, TotalLineCount={(dto.TotalLineCount is >= 0 ? dto.TotalLineCount.Value.ToString(CultureInfo.InvariantCulture) : "unknown")})"
                : string.Empty;
            sb.AppendLine($"- TRUNCATED{capInfo}: not all effect lines were returned. Re-run with a higher `maxLines` or inspect a " +
                          "narrower definition; lines are never silently dropped.");
        }

        if (sb.ToString().Contains("number of attached Territories", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("- *Engine Terminology Note*: In HUMANKIND's engine (`Settlement.TerritoryCount`), \"number of attached Territories\" counts **ALL territories belonging to the City — Main Territory + Attached Outposts** (minimum `1` per City, matching the count of `AttachedTerrs=[...]` in the HUD; e.g. a 1-territory City has `TerritoryCount=1`).");
        }

        string gameSpeedDurationNote = BuildGameSpeedDurationScalingNote(sb.ToString(), dto, view);
        if (gameSpeedDurationNote.Length > 0)
            sb.AppendLine(gameSpeedDurationNote);

        if (includeDiagnostics)
            sb.AppendLine("- READ-ONLY: static definition data only (public game knowledge). No order was dispatched, no game state " +
                          "changed, and no foreign/fogged instance data is exposed.");
        string formatted = sb.ToString().TrimEnd();
        return includeDiagnostics ? Cap(formatted) : formatted;
    }

    private static readonly Regex BaseTurnDurationRegex = new(
        @"\((\d+)\s+Turns?\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A number in static text does not tell us which status it represents,
    // whether speed scaling applies or how this definition handles rounding.
    internal static string BuildGameSpeedDurationScalingNote(
        string formattedBody, DefinitionInspectionDto dto, EmpireCompleteHumanView? view)
    {
        if (dto.DefinitionType == DefinitionInspectionCodes.DefinitionTypeStatus || dto.EffectiveDurationTurns >= 0 ||
            view?.Meta?.GameSpeedMultiplier is not float mult ||
            !float.IsFinite(mult) || mult <= 0f || mult == 1f ||
            string.IsNullOrEmpty(formattedBody) || !BaseTurnDurationRegex.IsMatch(formattedBody))
            return string.Empty;
        return $"- *Game-Speed Duration Scaling Note*: GameSpeedMultiplier=x{mult.ToString("R", CultureInfo.InvariantCulture)}. " +
            "Durations above are the tooltip text. For an engine-evaluated duration, use " +
            "`inspect_definition(definitionType=\"status\", definitionName=...)` with the status ID.";
    }

    private static bool AppendGroupLines(StringBuilder sb, string heading, List<string> lines)
    {
        if (lines.Count == 0) return false;
        sb.AppendLine($"{heading}:");
        foreach (string line in lines)
            sb.AppendLine($"- {line}");
        return true;
    }

    internal static List<string> CleanLines(List<string>? rawLines, bool clip = false)
    {
        var list = new List<string>();
        if (rawLines == null) return list;
        foreach (string? raw in rawLines)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string line = CleanMarkup(raw);
            if (line.Length == 0) continue;
            if (clip && line.Length > DefinitionInspectionCodes.MaxLineChars)
                line = line[..(DefinitionInspectionCodes.MaxLineChars - 3)] + "...";
            list.Add(line);
        }
        return list;
    }

    // v0.6.5 (EFF-004): strip HUMAN-UI rich-text tags and map common icon tokens to plain words (display layer only).
    private static readonly Regex HtmlTagRegex = new("</?[A-Za-z][^>]*>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex BracketTokenRegex = new(@"\[([A-Za-z0-9_]+)\]", RegexOptions.Compiled);
    private static readonly Regex DevPlaceholderTagRegex = new(@"\[TBD_[A-Za-z0-9_]+\]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DuplicateIconLabelRegex = new(@"\b(Food|Industry|Money|Science|Influence|Faith|Stability|War Support|Fame|Turn|Leverage|Resource|Follower|Pop)\s+\1(s)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Strips HUMANKIND rich-text markup / icon tokens from one engine line (display layer only).</summary>
    internal static string CleanMarkup(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string plain = DevPlaceholderTagRegex.Replace(HtmlTagRegex.Replace(raw!.Replace('\u00A0', ' ').Replace('\u202F', ' '), string.Empty), string.Empty);
        string text = DuplicateIconLabelRegex.Replace(WhitespaceRegex.Replace(BracketTokenRegex.Replace(plain, m => FormatCardIcon(plain, m)), " ").Trim(), "$1$2");
        return Regex.Replace(text, @"\bPop\s+Population\b", "Population", RegexOptions.IgnoreCase);
    }

    private static string MapIconToken(string token) => token switch
    {
        "FoodColored" or "Food" => "Food", "IndustryColored" or "Industry" => "Industry", "MoneyColored" or "Money" => "Money",
        "ScienceColored" or "Science" => "Science", "InfluenceColored" or "Influence" => "Influence", "FaithColored" or "Faith" => "Faith",
        "PublicOrderColored" or "PublicOrder" => "Stability", "Morale" => "War Support", "Population" => "Pop",
        "Workplace" => "Workplace slot", "CombatStrength" => "Combat Strength", "StealthDetection" => "Stealth Detection",
        "AttackRange" => "Attack Range", "MovementSpeed" => "Movement Speed", "VisionRange" => "Vision Range", "VisionHeight" => "Vision Height",
        "Bulletpoint" or "BulletPoint" => string.Empty,
        _ => token.Replace("Colored", string.Empty)
    };

    private static string Cap(string text) =>
        text.Length <= DefinitionInspectionCodes.MaxFormattedChars
            ? text
            : text[..Math.Max(0, DefinitionInspectionCodes.MaxFormattedChars - TruncationBanner.Length)].TrimEnd() + TruncationBanner;
}
