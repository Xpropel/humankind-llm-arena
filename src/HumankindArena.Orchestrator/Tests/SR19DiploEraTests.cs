using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-19 Diplomacy/Era/Society verification suite (diplo-era-eng):
    /// - SR19-DiploEra-1: SpawnAndCultureValidator fails closed when IsNextEraUnlocked == null on >= 0.6.20,
    ///   keeps NextEraLocked when false, and preserves legacy &lt; 0.6.20 behavior.
    /// - SR19-DiploEra-2: EnrichAdvanceEra narrows culture enum to available non-current options, annotates
    ///   transcend availability, skips narrowing while confirmation is pending, and is idempotent.
    /// - SR19-DiploEra-3: EnrichClaimWonder, EnrichEnactCivic, EnrichRepealCivic, and EnrichPickTenet narrow
    ///   enums strictly to own legal candidates (incl. unclaim hint, unknown cancel flags, tier-1 affinities).
    /// - SR19-DiploEra-4: EnrichResolveEvent narrows eventId to valid narrative GUIDs and actionable osmosis:
    ///   PlayerEventIds while excluding passive ScientificOsmosis and unavailable choices (idempotent).
    /// - SR19-DiploEra-5: SocietyWondersEventsExtractor emits Osmosis.UnboundCity warning on city==null plus
    ///   hygiene gate across all SR-19 diplo-era-eng owned files.
    /// </summary>
    public static class SR19DiploEraTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR19-DiploEra-1: SpawnAndCultureValidator fails closed on null IsNextEraUnlocked for live 0.6.20", () =>
            {
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr19-era-1",
                    ActionType = "adopt_culture",
                    Parameters = new Dictionary<string, string> { ["factionName"] = "Civilization_Era4_Franks" }
                };

                var liveNull = BuildBaseView("0.6.20", turn: 150);
                liveNull.EraAndCulture.IsNextEraUnlocked = null;
                liveNull.EraAndCulture.NextEraCultureOptions.Add(new NextCultureOptionDto
                {
                    FactionName = "Civilization_Era4_Franks", IsAvailable = true, Status = "Unlocked"
                });
                string? errNull = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, liveNull);
                Assert(errNull != null && errNull.Contains("NextEraUnlockStateUnknown", StringComparison.Ordinal),
                    "Live 0.6.20 must fail closed on null IsNextEraUnlocked, got: " + (errNull ?? "null"));

                var liveFalse = BuildBaseView("0.6.20", turn: 150);
                liveFalse.EraAndCulture.IsNextEraUnlocked = false;
                string? errFalse = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, liveFalse);
                Assert(errFalse != null && errFalse.Contains("NextEraLocked", StringComparison.Ordinal),
                    "IsNextEraUnlocked=false must keep NextEraLocked, got: " + (errFalse ?? "null"));

                var legacyNull = BuildBaseView("0.6.17", turn: 150);
                legacyNull.EraAndCulture.IsNextEraUnlocked = null;
                legacyNull.EraAndCulture.NextEraCultureOptions.Add(new NextCultureOptionDto
                {
                    FactionName = "Civilization_Era4_Franks", IsAvailable = true, Status = "Unlocked"
                });
                string? errLegacy = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, legacyNull);
                Assert(errLegacy == null,
                    "Legacy <0.6.20 with null IsNextEraUnlocked must stay compatible, got: " + errLegacy);
            });

            run("SR19-DiploEra-2: EnrichAdvanceEra narrows culture enum, annotates transcend, and is idempotent", () =>
            {
                var view = BuildBaseView("0.6.20", turn: 150);
                view.EraAndCulture.CurrentFactionName = "Civilization_Era3_Mississippi";
                view.EraAndCulture.IsNextEraUnlocked = true;
                view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
                {
                    new() { FactionName = "Civilization_Era4_Ottoman", IsAvailable = true, Status = "Unlocked" },
                    new() { FactionName = "Civilization_Era4_Franks", IsAvailable = true, Status = "Unlocked" },
                    new() { FactionName = "Civilization_Era4_Joseon", IsAvailable = false, Status = "LockedByOthers" },
                    new() { FactionName = "Civilization_Era3_Mississippi", IsAvailable = false, Status = "LockedByEra" }
                };

                var p = CloneParams("advance_era");
                DynamicActionSchemaPersonalizer.Enrich("advance_era", p, view);
                DynamicActionSchemaPersonalizer.Enrich("advance_era", p, view);

                var cultEnum = ReadEnum(p, "culture");
                Assert(cultEnum.SequenceEqual(new[] { "Civilization_Era4_Franks", "Civilization_Era4_Ottoman" }, StringComparer.Ordinal),
                    "Expected only sorted available non-current cultures, got: " + string.Join(",", cultEnum));
                string trDesc = p["properties"]!["transcend"]!["description"]!.GetValue<string>();
                Assert(trDesc.Contains("Transcendence unavailable (LockedByEra)", StringComparison.Ordinal),
                    "Expected transcend unavailable note, got: " + trDesc);
                Assert(CountMarker(trDesc) == 1 && CountMarker(p["properties"]!["culture"]!["description"]!.GetValue<string>()) == 1,
                    "EnrichAdvanceEra must be idempotent on double-enrich.");

                // While a culture reservation is pending unconfirmed, culture enum must NOT be narrowed.
                var pendingView = BuildBaseView("0.6.20", turn: 150);
                pendingView.EraAndCulture.IsNextEraUnlocked = true;
                pendingView.EraAndCulture.HasChosenNextFaction = true;
                pendingView.EraAndCulture.NextFactionName = "Civilization_Era4_Franks";
                pendingView.EraAndCulture.IsNextFactionConfirmed = false;
                pendingView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
                {
                    IsChosen = true, IsConfirmed = false, NextFactionName = "Civilization_Era4_Franks",
                    CanConfirm = true, CanCancel = true
                };
                pendingView.EraAndCulture.NextEraCultureOptions.Add(new NextCultureOptionDto
                {
                    FactionName = "Civilization_Era4_Ottoman", IsAvailable = true, Status = "Unlocked"
                });
                var pPending = CloneParams("advance_era");
                DynamicActionSchemaPersonalizer.Enrich("advance_era", pPending, pendingView);
                Assert(pPending["properties"]!["culture"]!["enum"] == null,
                    "Pending unconfirmed choice must leave advance_era culture enum un-narrowed.");
            });

            run("SR19-DiploEra-3: claim_wonder, enact_civic, repeal_civic, and pick_tenet narrow strictly to own legal candidates", () =>
            {
                var view = BuildBaseView("0.6.20", turn: 202);
                view.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
                {
                    new() { DefinitionName = "Wonder_B", CanClaimNow = true, Status = "Unclaimed" },
                    new() { DefinitionName = "Wonder_A", CanClaimNow = true, Status = "Unclaimed" },
                    new() { DefinitionName = "Wonder_Blocked", CanClaimNow = false, Status = "Claimed", ClaimerEmpireIndex = 1 },
                    new() { DefinitionName = "Wonder_OwnClaimed", CanClaimNow = false, IsClaimedByViewer = true, Status = "Claimed", ClaimerEmpireIndex = 0, ClaimedByEmpireIndex = 0, UnclaimAvailabilityKnown = true, CanUnclaimNow = true }
                };
                var pWonder = CloneParams("claim_wonder");
                DynamicActionSchemaPersonalizer.Enrich("claim_wonder", pWonder, view);
                DynamicActionSchemaPersonalizer.Enrich("claim_wonder", pWonder, view);
                Assert(ReadEnum(pWonder, "wonder").SequenceEqual(new[] { "Wonder_A", "Wonder_B" }, StringComparer.Ordinal),
                    "claim_wonder enum mismatch.");
                string wDesc = pWonder["properties"]!["wonder"]!["description"]!.GetValue<string>();
                Assert(wDesc.Contains("unclaim_wonder", StringComparison.Ordinal) && CountMarker(wDesc) == 1,
                    "claim_wonder should mention unclaim_wonder when releasable and stay idempotent: " + wDesc);

                view.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    new()
                    {
                        DefinitionName = "Civic_Open", CanEnactNow = true,
                        Choices = new List<CivicChoiceDto> { new() { ChoiceIndex = 0, Name = "C0" }, new() { ChoiceIndex = 1, Name = "C1" } }
                    },
                    new() { DefinitionName = "Civic_NoChoices", CanEnactNow = true, Choices = new List<CivicChoiceDto>() },
                    new() { DefinitionName = "Civic_RepealOk", ActiveChoiceName = "LawA", IsReversible = true, CancelFailureFlags = "None" },
                    new() { DefinitionName = "Civic_RepealUnknown", ActiveChoiceName = "LawB", IsReversible = true, CancelFailureFlags = null },
                    new() { DefinitionName = "Civic_RepealBlocked", ActiveChoiceName = "LawC", IsReversible = true, CancelFailureFlags = "HasChildCivic" },
                    new() { DefinitionName = "Civic_Irrev", ActiveChoiceName = "LawD", IsReversible = false, CancelFailureFlags = "None" }
                };
                var pEnact = CloneParams("enact_civic");
                DynamicActionSchemaPersonalizer.Enrich("enact_civic", pEnact, view);
                Assert(ReadEnum(pEnact, "civic").SequenceEqual(new[] { "Civic_Open" }, StringComparer.Ordinal) &&
                       pEnact["properties"]!["choice"]!["description"]!.GetValue<string>().Contains("Civic_Open=[0|1]", StringComparison.Ordinal),
                    "enact_civic narrowing mismatch.");

                var pRepeal = CloneParams("repeal_civic");
                DynamicActionSchemaPersonalizer.Enrich("repeal_civic", pRepeal, view);
                Assert(ReadEnum(pRepeal, "civic").SequenceEqual(new[] { "Civic_RepealOk", "Civic_RepealUnknown" }, StringComparer.Ordinal) &&
                       pRepeal["properties"]!["civic"]!["description"]!.GetValue<string>().Contains("CancelFailureFlags=unknown", StringComparison.Ordinal),
                    "repeal_civic narrowing mismatch.");

                view.Religion = new ReligionCompleteState
                {
                    StateReligionIndex = 1,
                    CurrentTierIndex = 0,
                    MaxTenetTierIndex = 3,
                    AvailableReligionAffinityNames = new List<string> { "Affinity_B", "Affinity_A" },
                    Tenets = new List<TenetDto>
                    {
                        new() { DefinitionName = "Tenet_T1_B", TierIndex = 1, IsAvailable = true },
                        new() { DefinitionName = "Tenet_T1_A", TierIndex = 1, IsAvailable = true },
                        new() { DefinitionName = "Tenet_T2", TierIndex = 2, IsAvailable = true },
                        new() { DefinitionName = "Tenet_Taken", TierIndex = 1, IsAvailable = false, OwnerReligionIndex = 2 }
                    }
                };
                var pTenet = CloneParams("pick_tenet");
                DynamicActionSchemaPersonalizer.Enrich("pick_tenet", pTenet, view);
                Assert(ReadEnum(pTenet, "tenet").SequenceEqual(new[] { "Tenet_T1_A", "Tenet_T1_B" }, StringComparer.Ordinal) &&
                       ReadEnum(pTenet, "religionAffinity").SequenceEqual(new[] { "Affinity_A", "Affinity_B" }, StringComparer.Ordinal),
                    "pick_tenet tier-1 / affinity narrowing mismatch.");
            });

            run("SR19-DiploEra-4: resolve_event narrows to valid narrative GUIDs and actionable osmosis offers", () =>
            {
                var view = BuildBaseView("0.6.20", turn: 296);
                view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 9001UL, Status = "City", MainTerritoryIndex = 1 });
                view.EventsAndNotifications.HasPendingNarrativeChoice = true;
                view.EventsAndNotifications.NarrativeListComplete = true;
                view.EventsAndNotifications.PendingNarrativeEvents = new List<NarrativeEventDto>
                {
                    new()
                    {
                        EventGuid = 4201UL,
                        ViewerEmpireIndex = 0,
                        ObservedAtTurn = 296,
                        ObservedLoadId = "sr19-l",
                        TriggerTurn = 296,
                        DefinitionName = "NarrativeEvent_Test_4201",
                        LocalizationArgs = new List<string>(),
                        Choices = new List<NarrativeChoiceDto>
                        {
                            new() { ChoiceIndex = 0, IsAvailable = true, FailureFlags = "None", Effects = new List<NarrativeEffectDto>() },
                            new() { ChoiceIndex = 1, IsAvailable = false, FailureFlags = "Disable", Effects = new List<NarrativeEffectDto>() },
                            new() { ChoiceIndex = 2, IsAvailable = true, FailureFlags = "None", Effects = new List<NarrativeEffectDto>() }
                        }
                    },
                    new()
                    {
                        EventGuid = 4202UL,
                        ViewerEmpireIndex = 0,
                        ObservedAtTurn = 296,
                        ObservedLoadId = "sr19-l",
                        TriggerTurn = 296,
                        DefinitionName = "NarrativeEvent_Test_4202",
                        LocalizationArgs = new List<string>(),
                        Choices = new List<NarrativeChoiceDto>
                        {
                            new() { ChoiceIndex = 0, IsAvailable = false, FailureFlags = "Disable", Effects = new List<NarrativeEffectDto>() }
                        }
                    }
                };
                string osmValid = "osmosis:" + new string('a', 32);
                string osmPassive = "osmosis:" + new string('b', 32);
                view.CultureAndCivics.OsmosisListComplete = true;
                view.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
                {
                    new()
                    {
                        PlayerEventId = osmValid, IsChoice = true, OsmosisType = "TechnologyForSale",
                        Receiver = 0, InfluencerEmpireIndex = 1, SettlementGuid = 9001UL, ItemName = "Technology_Era5_Test",
                        PurchaseOrderValid = true, DiscardOrderValid = true, PoolAllocationIndex = null
                    },
                    new()
                    {
                        PlayerEventId = osmPassive, IsChoice = false, OsmosisType = "ScientificOsmosis",
                        Receiver = 0, InfluencerEmpireIndex = 1, SettlementGuid = 9001UL, ItemName = "Technology_Era5_Passive",
                        PurchaseOrderValid = null, DiscardOrderValid = null, PoolAllocationIndex = null
                    }
                };

                var pEv = CloneParams("resolve_event");
                DynamicActionSchemaPersonalizer.Enrich("resolve_event", pEv, view);
                DynamicActionSchemaPersonalizer.Enrich("resolve_event", pEv, view);

                var ids = ReadEnum(pEv, "eventId");
                Assert(ids.SequenceEqual(new[] { "4201", osmValid }, StringComparer.Ordinal),
                    "Expected only valid narrative 4201 and actionable osmosis offer, got: " + string.Join(",", ids));
                string chDesc = pEv["properties"]!["choice"]!["description"]!.GetValue<string>();
                Assert(chDesc.Contains("4201=[0|2]", StringComparison.Ordinal) &&
                       chDesc.Contains("purchase|discard", StringComparison.Ordinal) &&
                       CountMarker(chDesc) == 1,
                    "resolve_event choice summary mismatch: " + chDesc);
            });

            run("SR19-DiploEra-5: SocietyWondersEventsExtractor Osmosis.UnboundCity warning and SR-19 hygiene", () =>
            {
                string root = FindRepoRoot();
                string extractorPath = Path.Combine(root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
                string extractorSrc = File.ReadAllText(extractorPath, Utf8NoBom);
                Assert(extractorSrc.Contains("Osmosis.UnboundCity:slot=", StringComparison.Ordinal) &&
                       !extractorSrc.Contains("SettlementSimulationEntityGUID", StringComparison.OrdinalIgnoreCase) ||
                       extractorSrc.Contains("view.DiagnosticsWarnings.Add(\"Osmosis.UnboundCity:slot=\"", StringComparison.Ordinal),
                    "Expected explicit Osmosis.UnboundCity diagnostic warning on city==null.");
                Assert(!extractorSrc.Contains("Osmosis.UnboundCity:slot=\" + osm.SettlementSimulationEntityGUID", StringComparison.Ordinal),
                    "Osmosis.UnboundCity warning must never emit settlement GUIDs.");

                string[] lfFiles =
                {
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SpawnAndCultureValidator.cs",
                    "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs",
                    "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Society.cs",
                    "src/HumankindArena.Orchestrator/Tests/SR19DiploEraTests.cs"
                };
                string[] crlfFiles = { "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs" };
                string[] forbidden = { "?? " + "0", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string rel in lfFiles.Concat(crlfFiles))
                {
                    string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, rel + " exceeds 1000L: " + lines);
                    foreach (string tok in forbidden)
                    {
                        if (tok == "?? " + "0" && rel.EndsWith("SocietyWondersEventsExtractor.cs", StringComparison.Ordinal))
                            continue;
                        Assert(!text.Contains(tok, StringComparison.Ordinal), rel + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), rel + " contains silent catch.");
                    if (crlfFiles.Contains(rel, StringComparer.Ordinal))
                        Assert(raw.Count(b => b == 0x0D) == raw.Count(b => b == 0x0A), rel + " must preserve pure CRLF.");
                    else
                        Assert(Array.IndexOf(raw, (byte)0x0D) < 0, rel + " must preserve pure LF.");
                }

                string socPartial = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Society.cs"), Utf8NoBom);
                Assert(!socPartial.Contains("PropEnum(", StringComparison.Ordinal),
                    "DynamicActionSchemaPersonalizer.Society.cs must not add PropEnum( call sites (MR05-Gamma-4 parity).");
            });
        }

        private static JsonObject CloneParams(string toolName)
        {
            var spec = TurnToolCatalog.AllSpecs[toolName];
            var def = (JsonObject)JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!;
            return (JsonObject)def["function"]!["parameters"]!;
        }

        private static string[] ReadEnum(JsonObject parameters, string propName) =>
            (parameters["properties"]?[propName]?["enum"] as JsonArray)?
                .Select(n => n!.GetValue<string>())
                .ToArray()
            ?? Array.Empty<string>();

        private static int CountMarker(string text)
        {
            const string marker = " Live note:";
            int count = 0, idx = 0;
            while ((idx = text.IndexOf(marker, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += marker.Length;
            }
            return count;
        }

        private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion, int turn) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "sr19-g",
                LoadId = "sr19-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = 9200,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true },
                    new() { EmpireIndex = 1 }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStockExact = 500m, InfluenceStockExact = 500m },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentFactionName = "Civilization_Era3_Mississippi" },
            CultureAndCivics = new CultureAndCivicsState(),
            Religion = new ReligionCompleteState(),
            WondersAndProjects = new WondersAndProjectsState(),
            EventsAndNotifications = new EventsAndNotificationsState()
        };

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
