using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound16DDeadFieldAndMagicTableHygieneTests
{
    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
        Run((name, body) =>
        {
            try
            {
                body();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR16D-1: Batch3SpawnAndCultureRendering ignores dead PendingSinceTurn on live v0.6.17 views while preserving pre-0.6.17 archive fixture compatibility", () =>
        {
            // (a) Live v0.6.17 view with stale PendingSinceTurn populated and FirstObservedPendingTurn null:
            //     neither cities banner nor cultures panel may read or emit PendingSinceTurn.
            var liveView = BuildPendingCultureView(bridgeVersion: "0.6.17", pendingSinceTurn: 68, firstObservedPendingTurn: null);
            string liveCities = EnginePanelInspector.InspectPanel(liveView, "cities", null);
            string liveCultures = EnginePanelInspector.InspectPanel(liveView, "cultures", null);
            Assert(liveCities.Contains("PENDING CONFIRMATION", StringComparison.Ordinal) &&
                   liveCities.Contains("CanConfirm=`True`", StringComparison.Ordinal) &&
                   liveCities.Contains("CanCancel=`True`", StringComparison.Ordinal) &&
                   !liveCities.Contains("PendingSinceTurn", StringComparison.Ordinal),
                $"Live v0.6.17 cities panel must render pending banner without dead PendingSinceTurn:\n{liveCities}");
            Assert(liveCultures.Contains("Next-Era Culture Choice — PENDING CONFIRMATION", StringComparison.Ordinal) &&
                   liveCultures.Contains("CanConfirm=`True`", StringComparison.Ordinal) &&
                   liveCultures.Contains("CanCancel=`True`", StringComparison.Ordinal) &&
                   !liveCultures.Contains("PendingSinceTurn", StringComparison.Ordinal),
                $"Live v0.6.17 cultures panel must omit dead PendingSinceTurn when FirstObservedPendingTurn is null:\n{liveCultures}");

            // (b) Live v0.6.17 view with FirstObservedPendingTurn populated: both panels surface FirstObservedPendingTurn and still ignore PendingSinceTurn.
            var liveObserved = BuildPendingCultureView(bridgeVersion: "0.6.17", pendingSinceTurn: 68, firstObservedPendingTurn: 65);
            string obsCities = EnginePanelInspector.InspectPanel(liveObserved, "cities", null);
            string obsCultures = EnginePanelInspector.InspectPanel(liveObserved, "cultures", null);
            Assert(obsCities.Contains("FirstObservedPendingTurn=`65`", StringComparison.Ordinal) &&
                   !obsCities.Contains("PendingSinceTurn", StringComparison.Ordinal),
                $"Live v0.6.17 cities panel must surface FirstObservedPendingTurn=65 without PendingSinceTurn:\n{obsCities}");
            Assert(obsCultures.Contains("FirstObservedPendingTurn=`65`", StringComparison.Ordinal) &&
                   !obsCultures.Contains("PendingSinceTurn", StringComparison.Ordinal),
                $"Live v0.6.17 cultures panel must surface FirstObservedPendingTurn=65 without PendingSinceTurn:\n{obsCultures}");

            // (c) Archived pre-0.6.17 views (e.g. CliSelfTestCommand v0.6.9 and empty BridgeVersion): preserve legacy PendingSinceTurn readout.
            foreach (string legacyVersion in new[] { "0.6.9", "" })
            {
                var archiveView = BuildPendingCultureView(bridgeVersion: legacyVersion, pendingSinceTurn: 68, firstObservedPendingTurn: null);
                string archiveCities = EnginePanelInspector.InspectPanel(archiveView, "cities", null);
                string archiveCultures = EnginePanelInspector.InspectPanel(archiveView, "cultures", null);
                Assert(archiveCities.Contains("PendingSinceTurn=`68`", StringComparison.Ordinal) &&
                       archiveCultures.Contains("PendingSinceTurn=`68`", StringComparison.Ordinal),
                    $"Legacy archive (`{legacyVersion}`) must preserve PendingSinceTurn=`68`.\nCities:\n{archiveCities}\nCultures:\n{archiveCultures}");
            }

            // (d) Legacy archive with PendingSinceTurn <= 0 / null preserves historic unknown/omitted behavior.
            var archiveUnknown = BuildPendingCultureView(bridgeVersion: "0.6.3", pendingSinceTurn: -1, firstObservedPendingTurn: null);
            string unknownCities = EnginePanelInspector.InspectPanel(archiveUnknown, "cities", null);
            string unknownCultures = EnginePanelInspector.InspectPanel(archiveUnknown, "cultures", null);
            Assert(!unknownCities.Contains("PendingSinceTurn", StringComparison.Ordinal) &&
                   unknownCultures.Contains("PendingSinceTurn=`unknown`", StringComparison.Ordinal),
                $"Legacy v0.6.3 archive with PendingSinceTurn=-1 must preserve legacy cities/cultures rendering.\nCities:\n{unknownCities}\nCultures:\n{unknownCultures}");
        });

        runTest("DeepR16D-2: Single shared native int.MaxValue PermanentStatusDurationSentinel across LateTelemetryInlineSummaries and LateWarTelemetryPanels (R23)", () =>
        {
            string root = FindRepoRoot();
            string inlineSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateTelemetryInlineSummaries.cs"));
            string warSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateWarTelemetryPanels.cs"));

            int inlineLegacyCount = Regex.Matches(inlineSrc, @"1_000_000_000").Count;
            int warLegacyCount = Regex.Matches(warSrc, @"1_000_000_000").Count;
            Assert(inlineLegacyCount == 0 &&
                   inlineSrc.Contains("internal const int PermanentStatusDurationSentinel = int.MaxValue;", StringComparison.Ordinal),
                $"LateTelemetryInlineSummaries.cs must define internal const PermanentStatusDurationSentinel = int.MaxValue with zero 1_000_000_000 literals (found {inlineLegacyCount}).");
            Assert(warLegacyCount == 0 &&
                   !warSrc.Contains("const int PermanentStatusDurationSentinel", StringComparison.Ordinal) &&
                   warSrc.Contains("LateTelemetryInlineSummaries.FormatActiveStatusDuration", StringComparison.Ordinal),
                $"LateWarTelemetryPanels.cs must not duplicate 1_000_000_000 or PermanentStatusDurationSentinel and must reuse LateTelemetryInlineSummaries.FormatActiveStatusDuration.");

            FieldInfo? sharedConst = typeof(LateTelemetryInlineSummaries).GetField(
                "PermanentStatusDurationSentinel",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(sharedConst != null && sharedConst.IsLiteral && sharedConst.IsAssembly &&
                   sharedConst.GetRawConstantValue() is int val && val == int.MaxValue,
                "LateTelemetryInlineSummaries.PermanentStatusDurationSentinel must be an internal const int == int.MaxValue (2147483647).");

            FieldInfo? duplicateConst = typeof(LateWarTelemetryPanels).GetField(
                "PermanentStatusDurationSentinel",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert(duplicateConst == null,
                "LateWarTelemetryPanels must not declare a duplicate PermanentStatusDurationSentinel constant.");

            // Runtime formatting parity: native int.MaxValue permanent sentinel vs large finite vs 0 vs finite vs null.
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 5, InitialDuration = int.MaxValue }) == "5t (permanent initial)" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) == "1000000000/1000000000t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) == "2147483646/2147483646t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 0, InitialDuration = 0 }) == "0t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 3, InitialDuration = 5 }) == "3/5t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(null) == "unknown",
                "FormatActiveStatusDuration must map only int.MaxValue to permanent while keeping 1_000_000_000/2_147_483_646 finite, native 0t, finite turns, and null->unknown.");

            var sb = new StringBuilder();
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new()
                    {
                        EntityGuid = 5001UL,
                        EntityKind = "Army",
                        Statuses = new List<ActiveStatusDto>
                        {
                            new() { DefinitionName = "Status_Supplied", LocalizedName = "Supplied", RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue, TurnWhenApplied = 10, State = "Running" },
                            new() { DefinitionName = "Status_Rallied", LocalizedName = "Rallied", RemainingTurns = 3, InitialDuration = 5, TurnWhenApplied = 40, State = "Running" }
                        }
                    }
                }
            };
            LateWarTelemetryPanels.AppendEntityStatuses(sb, data, 5001UL);
            string rendered = sb.ToString();
            Assert(rendered.Contains("Supplied (permanent, Applied=T10, State=Running)", StringComparison.Ordinal) &&
                   rendered.Contains("Rallied (3/5t, Applied=T40, State=Running)", StringComparison.Ordinal),
                $"LateWarTelemetryPanels.AppendEntityStatuses must format permanent and finite statuses consistently:\n{rendered}");
        });

        runTest("DeepR16D-3: ReligionAndCivicsPanels prefers live LocalizedName and dynamic localization over hardcoded Tier-0 Polytheism/Shamanism fallbacks", () =>
        {
            // (a) Live v0.6.17 view with custom live LocalizedName from Bridge: live LocalizedName must win over hardcoded Tier-0 aliases,
            //     and hardcoded Obelisk/Stone Circle strings must stay suppressed.
            var liveCustom = BuildReligionView(
                bridgeVersion: "0.6.17",
                tenet01Loc: "Solar Pantheon",
                tenet02Loc: "Spirit Walkers");
            string liveCustomPanel = EnginePanelInspector.InspectPanel(liveCustom, "religion", null);
            Assert(liveCustomPanel.Contains("AdoptedTenets=[Solar Pantheon (`ReligionTenet_Tier0_Tenet01`)]", StringComparison.Ordinal) &&
                   liveCustomPanel.Contains("- Solar Pantheon (`ReligionTenet_Tier0_Tenet01`)", StringComparison.Ordinal) &&
                   liveCustomPanel.Contains("- Spirit Walkers (`ReligionTenet_Tier0_Tenet02`)", StringComparison.Ordinal) &&
                   !liveCustomPanel.Contains("Obelisk of the Gods", StringComparison.Ordinal) &&
                   !liveCustomPanel.Contains("Stone Circle", StringComparison.Ordinal),
                $"Live v0.6.17 religion panel must prefer live LocalizedName and omit hardcoded Holy Site unlock notes:\n{liveCustomPanel}");

            // (b) Live v0.6.17 view with standard English LocalizedName from Bridge (e.g. Polytheism / Shamanism): renders cleanly.
            var liveStandard = BuildReligionView(
                bridgeVersion: "0.6.17",
                tenet01Loc: "Polytheism",
                tenet02Loc: "Shamanism");
            string liveStandardPanel = EnginePanelInspector.InspectPanel(liveStandard, "religion", null);
            Assert(liveStandardPanel.Contains("AdoptedTenets=[Polytheism (`ReligionTenet_Tier0_Tenet01`)]", StringComparison.Ordinal) &&
                   liveStandardPanel.Contains("- Polytheism (`ReligionTenet_Tier0_Tenet01`)", StringComparison.Ordinal) &&
                   liveStandardPanel.Contains("- Shamanism (`ReligionTenet_Tier0_Tenet02`)", StringComparison.Ordinal),
                $"Live v0.6.17 religion panel with Bridge-supplied English LocalizedName must render both Tier-0 tenets cleanly:\n{liveStandardPanel}");

            // (c) Live v0.6.17 view with missing LocalizedName: must NOT use hardcoded PolytheismTitle/ShamanismTitle branches.
            var liveMissingLoc = BuildReligionView(
                bridgeVersion: "0.6.17",
                tenet01Loc: null,
                tenet02Loc: null);
            string liveMissingPanel = EnginePanelInspector.InspectPanel(liveMissingLoc, "religion", null);
            string? dynamic01 = OfficialEnglishLocalization.ResolveOfficialTitle("ReligionTenet_Tier0_Tenet01", null)
                ?? OfficialEnglishLocalization.TryResolveExactEnKey(
                    "%Effect_ReligionBonus_Tier0_Tenet01Title",
                    "%ReligionBonus_Tier0_Tenet01Title",
                    "%ReligionTenet_Tier0_Tenet01_Title");
            string? dynamic02 = OfficialEnglishLocalization.ResolveOfficialTitle("ReligionTenet_Tier0_Tenet02", null)
                ?? OfficialEnglishLocalization.TryResolveExactEnKey(
                    "%Effect_ReligionBonus_Tier0_Tenet02Title",
                    "%ReligionBonus_Tier0_Tenet02Title",
                    "%ReligionTenet_Tier0_Tenet02_Title");
            if (string.IsNullOrWhiteSpace(dynamic01))
            {
                Assert(liveMissingPanel.Contains("AdoptedTenets=[`ReligionTenet_Tier0_Tenet01`]", StringComparison.Ordinal) &&
                       !liveMissingPanel.Contains("Polytheism (`ReligionTenet_Tier0_Tenet01`)", StringComparison.Ordinal),
                    $"Live v0.6.17 without LocalizedName must not invoke hardcoded Polytheism alias:\n{liveMissingPanel}");
            }
            else
            {
                Assert(liveMissingPanel.Contains($"AdoptedTenets=[{dynamic01} (`ReligionTenet_Tier0_Tenet01`)]", StringComparison.Ordinal),
                    $"Live v0.6.17 with dynamic title `{dynamic01}` must use it:\n{liveMissingPanel}");
            }
            if (string.IsNullOrWhiteSpace(dynamic02))
            {
                Assert(liveMissingPanel.Contains("- `ReligionTenet_Tier0_Tenet02`", StringComparison.Ordinal) &&
                       !liveMissingPanel.Contains("Shamanism (`ReligionTenet_Tier0_Tenet02`)", StringComparison.Ordinal),
                    $"Live v0.6.17 without LocalizedName must not invoke hardcoded Shamanism alias:\n{liveMissingPanel}");
            }
            else
            {
                Assert(liveMissingPanel.Contains($"- {dynamic02} (`ReligionTenet_Tier0_Tenet02`)", StringComparison.Ordinal),
                    $"Live v0.6.17 with dynamic title `{dynamic02}` must use it:\n{liveMissingPanel}");
            }

            // (d) Legacy pre-0.6.17 archive view preserves legacy Holy Site unlock annotations and LocalizedName rendering.
            var legacyArchive = BuildReligionView(
                bridgeVersion: "0.6.9",
                tenet01Loc: "Polytheism",
                tenet02Loc: "Shamanism");
            string legacyPanel = EnginePanelInspector.InspectPanel(legacyArchive, "religion", null);
            Assert(legacyPanel.Contains("Polytheism (`ReligionTenet_Tier0_Tenet01`)", StringComparison.Ordinal) &&
                   legacyPanel.Contains("Shamanism (`ReligionTenet_Tier0_Tenet02`)", StringComparison.Ordinal) &&
                   legacyPanel.Contains("Obelisk of the Gods", StringComparison.Ordinal) &&
                   legacyPanel.Contains("Stone Circle", StringComparison.Ordinal),
                $"Legacy pre-0.6.17 religion panel must keep archive compatibility:\n{legacyPanel}");

            // (e) Source contract: hardcoded Tier-0 PolytheismTitle/ShamanismTitle keys are strictly gated behind !liveView.
            string root = FindRepoRoot();
            string relSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ReligionAndCivicsPanels.cs"));
            int gateIdx = relSrc.IndexOf("if (!liveView)", StringComparison.Ordinal);
            int polyIdx = relSrc.IndexOf("%ReligionTenet_Tier0_PolytheismTitle", StringComparison.Ordinal);
            int shamIdx = relSrc.IndexOf("%ReligionTenet_Tier0_ShamanismTitle", StringComparison.Ordinal);
            Assert(gateIdx > 0 && polyIdx > gateIdx && shamIdx > gateIdx,
                "ReligionAndCivicsPanels.cs must strictly gate %ReligionTenet_Tier0_PolytheismTitle and %ReligionTenet_Tier0_ShamanismTitle behind if (!liveView).");
        });

        runTest("DeepR16D-4: Strict line caps, zero LocalEmpire/EffectMapper, and Contracts dead/FoW-withheld/legacy provenance docs with 100% binary & JSON serialization parity", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/Batch3SpawnAndCultureRendering.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650, true),
                ("src/HumankindArena.Contracts/MapAndSettlementModels.cs", 980, true),
                ("src/HumankindArena.Contracts/MilitaryAndDiplomacyModels.cs", 985, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound16DDeadFieldAndMagicTableHygieneTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal) &&
                           !raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            // Verify Contracts XML provenance docs exist on all required dead / FoW-withheld / legacy-only properties.
            string mapModels = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Contracts", "MapAndSettlementModels.cs"));
            string milModels = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Contracts", "MilitaryAndDiplomacyModels.cs"));

            Assert(mapModels.Contains("StealTerritoryCost", StringComparison.Ordinal) &&
                   mapModels.Contains("placeholder <c>0</c>", StringComparison.Ordinal) &&
                   mapModels.Contains("Reserved/unpopulated on v0.6.17 (default <c>0</c>)", StringComparison.Ordinal) &&
                   mapModels.Contains("Reserved/unpopulated on v0.6.17 (default <c>-1</c>)", StringComparison.Ordinal) &&
                   Regex.Matches(mapModels, @"PlayerViewBoundary\.SafePlacementComponents").Count >= 10,
                "MapAndSettlementModels.cs must document StealTerritoryCost, SettlementActionSummaryDto.TargetGuid/TargetTerritoryIndex, and all 10 FoW-withheld DistrictPlacementOptionDto fields.");

            foreach (string requiredNote in new[]
            {
                "Unpopulated per-army on v0.6.17 (always <c>null</c>)",
                "Unpopulated per-army on v0.6.17 (always empty)",
                "IncomingPayment",
                "TradeResourcesSummary",
                "CampRequestDto.OfferedCampGuids",
                "CongressOptionDto.DeclarationAffordable",
                "CongressOptionDto.DeclarationFlags"
            })
            {
                Assert(milModels.Contains(requiredNote, StringComparison.Ordinal),
                    $"MilitaryAndDiplomacyModels.cs is missing required provenance doc fragment: `{requiredNote}`.");
            }

            // Keep legacy field names readable. The new Contracts assembly and its consumers are deployed together.
            (Type Type, string Prop, Type ExpectedType)[] binaryChecks =
            {
                (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.StealTerritoryCost), typeof(float?)),
                (typeof(SettlementActionSummaryDto), nameof(SettlementActionSummaryDto.TargetGuid), typeof(ulong?)),
                (typeof(SettlementActionSummaryDto), nameof(SettlementActionSummaryDto.TargetTerritoryIndex), typeof(int?)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.SettlementGain), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.OverallFims), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.RelocationLoss), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.BreakdownEmpireGain), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.BreakdownSettlementGain), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.PreviousFimsOnTile), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.FimsOnTile), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.OverallGains), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.OverallLosses), typeof(FimsDto)),
                (typeof(DistrictPlacementOptionDto), nameof(DistrictPlacementOptionDto.FimsTier), typeof(int?)),
                (typeof(ArmyCompleteState), nameof(ArmyCompleteState.CanBeAttackPreviewTarget), typeof(bool?)),
                (typeof(ArmyCompleteState), nameof(ArmyCompleteState.AttackPreviewUnavailableReason), typeof(string)),
                (typeof(MajorDiplomaticRelationDto), nameof(MajorDiplomaticRelationDto.IncomingPayment), typeof(DemandPaymentDto)),
                (typeof(MajorDiplomaticRelationDto), nameof(MajorDiplomaticRelationDto.TradeResourcesSummary), typeof(List<string>)),
                (typeof(CampRequestDto), nameof(CampRequestDto.OfferedCampGuids), typeof(List<ulong>)),
                (typeof(CongressOptionDto), nameof(CongressOptionDto.DeclarationAffordable), typeof(bool?)),
                (typeof(CongressOptionDto), nameof(CongressOptionDto.DeclarationFlags), typeof(string))
            };
            foreach (var (type, propName, expectedType) in binaryChecks)
            {
                PropertyInfo? pi = type.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
                Assert(pi != null && pi.PropertyType == expectedType && pi.CanRead && pi.CanWrite &&
                       pi.GetCustomAttribute<ObsoleteAttribute>() == null,
                    $"Contract shape check failed on {type.Name}.{propName} (expected non-obsolete {expectedType.Name}).");
            }

            // Round-trip serialization preserves null vs 0 / false / empty distinctly.
            var placement = new DistrictPlacementOptionDto { TileIndex = 42, Column = 2, Row = 1, TerritoryIndex = 3 };
            var placementRoundTrip = JsonSerializer.Deserialize<DistrictPlacementOptionDto>(JsonSerializer.Serialize(placement))!;
            Assert(placementRoundTrip.SettlementGain == null && placementRoundTrip.OverallFims == null &&
                   placementRoundTrip.RelocationLoss == null && placementRoundTrip.BreakdownEmpireGain == null &&
                   placementRoundTrip.BreakdownSettlementGain == null && placementRoundTrip.PreviousFimsOnTile == null &&
                   placementRoundTrip.FimsOnTile == null && placementRoundTrip.OverallGains == null &&
                   placementRoundTrip.OverallLosses == null && placementRoundTrip.FimsTier == null,
                "DistrictPlacementOptionDto FoW-withheld fields must serialize/deserialize as null by default.");

            var terrZero = new TerritoryCompleteState { TerritoryIndex = 1, StealTerritoryCost = 0f };
            var terrNull = new TerritoryCompleteState { TerritoryIndex = 2, StealTerritoryCost = null };
            var rtZero = JsonSerializer.Deserialize<TerritoryCompleteState>(JsonSerializer.Serialize(terrZero))!;
            var rtNull = JsonSerializer.Deserialize<TerritoryCompleteState>(JsonSerializer.Serialize(terrNull))!;
            Assert(rtZero.StealTerritoryCost == 0f && rtNull.StealTerritoryCost == null,
                "TerritoryCompleteState.StealTerritoryCost must preserve native 0f distinct from null.");

            var armyDefault = JsonSerializer.Deserialize<ArmyCompleteState>(JsonSerializer.Serialize(new ArmyCompleteState()))!;
            var relDefault = JsonSerializer.Deserialize<MajorDiplomaticRelationDto>(JsonSerializer.Serialize(new MajorDiplomaticRelationDto()))!;
            Assert(armyDefault.CanBeAttackPreviewTarget == null && armyDefault.AttackPreviewUnavailableReason == null &&
                   relDefault.IncomingPayment == null && relDefault.TradeResourcesSummary == null,
                "Military/diplomacy legacy DTO properties must default fail-closed through JSON round-trip.");
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildPendingCultureView(
        string bridgeVersion,
        int? pendingSinceTurn,
        int? firstObservedPendingTurn) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-r16d",
                LoadId = "load-r16d",
                SandboxFrame = 1600,
                Turn = 68,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Alpha Republic",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentFactionName = "Faction_Era2_Greeks",
                CurrentFactionLocalizedName = "Greeks",
                AffinityOrientation = "Scientist",
                EraStarsEarned = 7,
                EraStarsRequired = 7,
                IsNextEraUnlocked = true,
                HasChosenNextFaction = true,
                IsNextFactionConfirmed = false,
                NextFactionName = "Faction_Era3_Medieval",
                NextFactionChoice = new NextFactionChoiceDto
                {
                    NextFactionName = "Faction_Era3_Medieval",
                    NextFactionDisplayName = "Medieval Culture",
                    IsChosen = true,
                    IsConfirmed = false,
                    CanConfirm = true,
                    CanCancel = true,
                    PendingSinceTurn = pendingSinceTurn,
                    FirstObservedPendingTurn = firstObservedPendingTurn
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                InfluenceStock = 300f,
                CityCap = 4,
                CityCountingTowardCap = 1
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 791UL,
                    Name = "Athens",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    Column = 20,
                    Row = 15,
                    MainTerritoryIndex = 1,
                    AttachedTerritoryIndices = new List<int> { 1 },
                    Population = 8f,
                    PopulationLimit = 12f,
                    StabilityCurrent = 85f,
                    StabilityTarget = 85f,
                    CurrentPublicOrderState = "Stable",
                    TargetPublicOrderState = "Stable"
                }
            }
        };

    private static EmpireCompleteHumanView BuildReligionView(
        string bridgeVersion,
        string? tenet01Loc,
        string? tenet02Loc) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-r16d-rel",
                LoadId = "load-r16d-rel",
                SandboxFrame = 1610,
                Turn = 40,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Alpha Republic",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Economy = new EconomyAndResourcesState
            {
                TotalCitiesPopulation = 12,
                TotalArmiesPopulation = 2
            },
            Religion = new ReligionCompleteState
            {
                StateReligionIndex = 1,
                StateReligionName = "Sun Faith",
                StateReligionHolySiteCount = 1,
                StateReligionHolySiteCap = 2,
                CurrentTierIndex = 0,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new()
                    {
                        ReligionIndex = 1,
                        Name = "Sun Faith",
                        FounderEmpireIndex = 0,
                        LeaderEmpireIndex = 0,
                        Tier = 0,
                        FollowersCount = 14,
                        HolySitesCount = 1,
                        AdoptedTenetNames = new List<string> { "ReligionTenet_Tier0_Tenet01" }
                    }
                },
                Tenets = new List<TenetDto>
                {
                    new()
                    {
                        DefinitionName = "ReligionTenet_Tier0_Tenet01",
                        LocalizedName = tenet01Loc,
                        TierIndex = 0,
                        OwnerReligionIndex = 1,
                        IsAvailable = false
                    },
                    new()
                    {
                        DefinitionName = "ReligionTenet_Tier0_Tenet02",
                        LocalizedName = tenet02Loc,
                        TierIndex = 0,
                        OwnerReligionIndex = -1,
                        IsAvailable = true
                    }
                }
            }
        };
}
