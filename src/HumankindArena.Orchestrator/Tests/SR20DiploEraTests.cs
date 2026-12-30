using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-20 Diplomacy/Era/Coverage verification suite (diplo-era-eng):
    /// - SR20-DiploEra-1 (D09): City 838 F435->F438 readout separates city raw, city base and affinity values,
    ///   and empire nets; Guide/Describe/AffinityPalette disclose scope/locks/post-off cooldown/unpreviewed
    ///   without hardcoding post-hoc deltas.
    /// - SR20-DiploEra-2 (D09): MetaEraEconomyExtractor Builder/Scientist branches, live 0.6.20 prompt
    ///   ActiveModeCity + disabled-reason echo, and CityModeAlreadyActiveElsewhere when CityOrderValid==null.
    /// - SR20-DiploEra-3 (#724): Merchant positive MoneyNet-only Era Star rule appears in both live 0.6.20
    ///   and legacy CoreAndEconomyPromptSection + ProgressionAndSocietyPanels (<= 905L CRLF).
    /// - SR20-DiploEra-4 (#724): Diagnostic warnings (EraStars.FallbackToAiSnapshot, CultureChoice.UiFallback,
    ///   CultureChoice.FrameSkew, CultureLocks.ManagerUnavailable/PoolMismatch, WonderEwcLink.Unmatched:,
    ///   SomeSitesOmittedForUnseenRadius boolean-only, and CitySelectionRequired guidance).
    /// - SR20-DiploEra-5 (D19): CoverageGatePort 4-tier breakdown keeps baseline-0618.csv frozen, preserves
    ///   SR10/SR23/SR24 guards, and passes line-cap/EOL/BOM/purity checks across all SR-20 diplo-era-eng files.
    /// </summary>
    public static class SR20DiploEraTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private const string FrozenBaselineSha = "a488b1347099b5f408d63494bd6dc76f1208d31c80005f326002c5b2ceb543cf";

        public static void Register(Action<string, Action> run)
        {
            run("SR20-DiploEra-1 (D09): City 838 side-by-side separation and no-formula disclosure", () =>
            {
                var before = BuildBuilderView(frame: 435, toggledOn: false, ind: 8m, indBefore: 8m, indAfter: 8m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 3m, empSci: 3m, empMon: 2.5m);
                var after = BuildBuilderView(frame: 438, toggledOn: true, ind: 14m, indBefore: 8m, indAfter: 14m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 3m, empSci: 0m, empMon: -0.5m);

                string guide = AffinityChoicePanel.Guide(before);
                Assert(guide.Contains("max 1 city empire-wide", StringComparison.OrdinalIgnoreCase) &&
                       guide.Contains("MinActiveLockTurns=0", StringComparison.Ordinal) &&
                       guide.Contains("CooldownDuration", StringComparison.Ordinal) &&
                       guide.Contains("Unpreviewed", StringComparison.Ordinal) &&
                       !guide.Contains("1:1", StringComparison.Ordinal) &&
                       !guide.Contains("Science + Money", StringComparison.OrdinalIgnoreCase),
                    "Builder Guide must disclose scope/locks/cooldown/unpreviewed without a hardcoded conversion formula: " + guide);

                string preDesc = AffinityChoicePanel.Describe(before, before.EraAndCulture.AffinityTargets.Targets[0]);
                Assert(preDesc.Contains("queue input Ind=8/city Sci=3/city Money=3", StringComparison.Ordinal) &&
                       preDesc.Contains("city Ind (base=8, with affinity=8)/Sci (base=3, with affinity=3)", StringComparison.Ordinal) &&
                       preDesc.Contains("empire net Research=3/Money=2.5", StringComparison.Ordinal) &&
                       preDesc.Contains("unpreviewed", StringComparison.OrdinalIgnoreCase),
                    "Pre-activation Describe must disclose current readings and unpreviewed empire effect: " + preDesc);

                string postDesc = AffinityChoicePanel.Describe(after, after.EraAndCulture.AffinityTargets.Targets[0]);
                Assert(postDesc.Contains("queue input Ind=14/city Sci=3/city Money=3", StringComparison.Ordinal) &&
                       postDesc.Contains("city Ind (base=8, with affinity=14)/Sci (base=3, with affinity=3)", StringComparison.Ordinal) &&
                       postDesc.Contains("empire net Research=0/Money=-0.5", StringComparison.Ordinal),
                    "Post-activation Describe must separate city raw, current modifiers, and empire nets: " + postDesc);

                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr20-builder-838",
                    ActionType = "use_affinity_ability",
                    Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "838" }
                };
                before.Meta.GameId = after.Meta.GameId = "builder-838";
                before.Meta.SeatObservationSequence = 20;
                after.Meta.SeatObservationSequence = 21;
                before.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(435);
                after.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(438);
                var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderToggleIndustryModeAt",
                    ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderResponse = "Valid", PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1 };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.Applied &&
                       fb.Contains("post-off cooldown 10t", StringComparison.Ordinal) &&
                       fb.Contains("City per turn: Queue input 8 -> 14, City Science 3 -> 3, City Money 3 -> 3", StringComparison.Ordinal) &&
                       fb.Contains("City modifiers by frame: Ind 8->8 then 8->14, Sci 3->3 then 3->3", StringComparison.Ordinal) &&
                       fb.Contains("Empire net/turn: Research 3 -> 0, Money 2.5 -> -0.5", StringComparison.Ordinal),
                    "AffinityEvidence must separate all three tiers and cooldown cleanly, got: " + outcome + " | " + fb);
                Assert(fb.Contains("city queue Industry +6", StringComparison.Ordinal), "wrong actual queue change");
                ticket.ActionId = "other";
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after).Outcome ==
                    OrderOutcomeKind.PendingOrUnverified, "An unrelated ticket confirmed a change.");

                string schemaJson = JsonSerializer.Serialize(TurnToolCatalog.AffinityDefinition(TurnToolCatalog.AllSpecs["use_affinity"], before));
                Assert(schemaJson.Contains("max 1 active empire-wide", StringComparison.Ordinal) &&
                       schemaJson.Contains("Unpreviewed", StringComparison.Ordinal),
                    "AffinityPalette must disclose max-1-city and unpreviewed yield diversion: " + schemaJson);
            });

            run("SR20-DiploEra-2 (D09): Builder/Scientist extractor, live prompt ActiveModeCity, and null-CityOrderValid guard", () =>
            {
                string root = FindRepoRoot();
                string affMetaSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.Affinity.cs"), Utf8NoBom);
                Assert(affMetaSrc.Contains("BuilderAffinityInfo", StringComparison.Ordinal) &&
                       affMetaSrc.Contains("ScientistAffinityInfo", StringComparison.Ordinal) &&
                       affMetaSrc.Contains("me.Settlements", StringComparison.Ordinal) &&
                       affMetaSrc.Contains("WriteToggledModeStatus", StringComparison.Ordinal) &&
                       !affMetaSrc.Contains("me.BuilderAffinityInfo", StringComparison.Ordinal) &&
                       !affMetaSrc.Contains("me.ScientistAffinityInfo", StringComparison.Ordinal),
                    "MetaEraEconomyExtractor.Affinity.cs must extract Builder/Scientist from per-city me.Settlements.");

                var active = BuildBuilderView(frame: 438, toggledOn: true, ind: 14m, indBefore: 8m, indAfter: 14m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 3m, empSci: 0m, empMon: -0.5m);
                active.EraAndCulture.AffinityTargets.Targets[0].MinActiveLockTurns = 2;
                var manuals = new ManualRepository();
                var (prompt, _) = TurnPromptAssembler.Assemble(active, manuals);
                Assert(prompt.Contains("ActiveModeCity=`838`", StringComparison.Ordinal) &&
                       prompt.Contains("post-off cooldown=`10t`", StringComparison.Ordinal) &&
                       prompt.Contains("use_affinity` unavailable", StringComparison.Ordinal),
                    "Live 0.6.20 prompt must display ActiveModeCity and disabled reason.");

                // CityModeAlreadyActiveElsewhere must still block when CityOrderValid == null.
                var secondCity = BuildBuilderView(frame: 438, toggledOn: true, ind: 14m, indBefore: 8m, indAfter: 14m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 3m, empSci: 0m, empMon: -0.5m);
                secondCity.Settlements.Add(new SettlementCompleteState { SettlementGuid = 900UL, Name = "Second", Status = "City" });
                secondCity.EraAndCulture.AffinityTargets.Targets.Add(new AffinityChoice
                {
                    TargetId = 900UL,
                    ToggledOn = false,
                    CooldownTurns = 0,
                    FailureFlags = "None",
                    CityOrderValid = null
                });
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr20-second-city",
                    ActionType = "use_affinity_ability",
                    Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "900" }
                };
                string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, secondCity);
                Assert(err != null && err.Contains("CityModeAlreadyActiveElsewhere", StringComparison.Ordinal) && err.Contains("838", StringComparison.Ordinal),
                    "Validator must block second city when CityOrderValid==null and another city is ToggledOn, got: " + (err ?? "null"));
            });

            run("SR20-DiploEra-3 (#724): Merchant MoneyNet-only Era Star rule in live 0.6.20 and legacy prompts/panels", () =>
            {
                var manuals = new ManualRepository();
                foreach (string ver in new[] { "0.6.20", "0.6.17" })
                {
                    var v = BuildBuilderView(frame: 100, toggledOn: false, ind: 8m, indBefore: 8m, indAfter: 8m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 5m, empSci: 3m, empMon: 5m);
                    v.Meta.BridgeVersion = ver;
                    v.EraAndCulture.CurrentEraIndex = 1;
                    v.EraAndCulture.EraStars.Add(new EraStarDto { DefinitionName = "EraStar_Merchant", Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 50f, CurrentScoreExact = 50m, NextThreshold = 100f, NextThresholdExact = 100m, FameReward = 100f, FameRewardExact = 100m, FameRewardKnown = true });
                    var (prompt, _) = TurnPromptAssembler.Assemble(v, manuals);
                    string panel = EnginePanelInspector.InspectPanel(v, "cultures", null);
                    Assert(prompt.Contains("accrues positive `MoneyNet` income ONLY per turn", StringComparison.Ordinal) &&
                           panel.Contains("Merchant Star Rule", StringComparison.Ordinal) &&
                           panel.Contains("MoneyNet", StringComparison.Ordinal),
                        $"Bridge {ver} must surface Merchant MoneyNet-only rule in both prompt and cultures panel.");
                }
            });

            run("SR20-DiploEra-4 (#724): Diagnostic warnings and fail-closed wonder guidance", () =>
            {
                string root = FindRepoRoot();
                string eraStarSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/EraStarProgress.cs"), Utf8NoBom);
                string metaSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs"), Utf8NoBom);
                string cultureSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/CultureReadings.cs"), Utf8NoBom);
                string wondersSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs"), Utf8NoBom);
                string previewSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs"), Utf8NoBom);
                string enrichSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs"), Utf8NoBom);
                string panelSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs"), Utf8NoBom);
                string surveySrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/LiveCityCatalog.cs"), Utf8NoBom);

                Assert(eraStarSrc.Contains("EraStars.FallbackToAiSnapshot", StringComparison.Ordinal) &&
                       metaSrc.Contains("ExtractEraStarProgress(ec, me, uiInfo, view.Meta.Turn, view.DiagnosticsWarnings)", StringComparison.Ordinal),
                    "EraStarProgress fallback warning missing.");
                Assert(metaSrc.Contains("CultureChoice.UiFallback", StringComparison.Ordinal) &&
                       metaSrc.Contains("CultureChoice.FrameSkew", StringComparison.Ordinal),
                    "NextFactionChoice fallback/skew warnings missing.");
                Assert(cultureSrc.Contains("!CivManagerField.IsStatic", StringComparison.Ordinal) &&
                       cultureSrc.Contains("CultureLocks.ManagerUnavailable", StringComparison.Ordinal) &&
                       cultureSrc.Contains("CultureLocks.PoolMismatch", StringComparison.Ordinal),
                    "CultureReadings static guard and warnings missing.");
                Assert(wondersSrc.Contains("WonderEwcLink.Unmatched:", StringComparison.Ordinal),
                    "SocietyWondersEventsExtractor.WondersProjects unmatched EWC warning missing.");
                Assert(previewSrc.Contains("SomeSitesOmittedForUnseenRadius", StringComparison.Ordinal) &&
                       !previewSrc.Contains("omittedCount", StringComparison.OrdinalIgnoreCase),
                    "WonderPlacementPreviewOrders must emit boolean-only SomeSitesOmittedForUnseenRadius warning with no count leak.");
                Assert(enrichSrc.Contains("CitySelectionRequired", StringComparison.Ordinal) &&
                       new[]{enrichSrc,panelSrc}.All(s=>s.Contains("map_city(cityId=",StringComparison.Ordinal) &&
                           s.Contains("previewItem=",StringComparison.Ordinal) && !s.Contains("<cityId>:placements",StringComparison.Ordinal)) &&
                       surveySrc.Contains(":placements",StringComparison.Ordinal) &&
                       surveySrc.Contains("item.IsEmpireWideConstruction!=true",StringComparison.Ordinal),
                    "Only the city-scoped map_city preview handles wonders. Keep :placements for districts.");
            });

            run("SR20-DiploEra-5 (D19): CoverageGatePort baseline lock, 4-tier partial, and SR-20 hygiene", () =>
            {
                string root = FindRepoRoot();
                string baseSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "tools/PlayerDataAudit/baseline-0618.csv")))).ToLowerInvariant();
                Assert(baseSha == FrozenBaselineSha, "baseline-0618.csv SHA-256 changed: " + baseSha);

                string tiersSrc = File.ReadAllText(Path.Combine(root, "tools/PlayerDataAudit/CoverageGatePort.Tiers.cs"), Utf8NoBom);
                Assert(tiersSrc.Contains("EmptyCollectionOnly", StringComparison.Ordinal) &&
                       tiersSrc.Contains("OnlyNeg1", StringComparison.Ordinal) &&
                       tiersSrc.Contains("OnlyZero", StringComparison.Ordinal) &&
                       tiersSrc.Contains("LiveDelta", StringComparison.Ordinal) &&
                       tiersSrc.Contains("ActionConfirmed", StringComparison.Ordinal) &&
                       tiersSrc.Contains("WriteTiersCsv", StringComparison.Ordinal),
                    "CoverageGatePort.Tiers.cs missing required 4-tier breakdown members.");

                var targets = new (string Rel, int MaxLines, bool ExpectCrlf)[]
                {
                    ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 920, false),
                    ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.Affinity.cs", 500, false),
                    ("src/HumankindLLMBridge/Extractors/EraStarProgress.cs", 970, false),
                    ("src/HumankindLLMBridge/Extractors/CultureReadings.cs", 970, false),
                    ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs", 970, false),
                    ("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs", 980, false),
                    ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 150, false),
                    ("src/HumankindArena.Orchestrator/Tools/Catalog/AffinityPalette.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/AffinityEvidence.cs", 500, false),
                    ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970, true),
                    ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, true),
                    ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, true),
                    ("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs", 1000, false),
                    ("tools/PlayerDataAudit/CoverageGatePort.Models.cs", 500, false),
                    ("tools/PlayerDataAudit/CoverageGatePort.cs", 500, false),
                    ("tools/PlayerDataAudit/CoverageGatePort.Tiers.cs", 500, false),
                    ("tools/PlayerDataAudit/CoverageGatePort.SelfTest.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR20DiploEraTests.cs", 1000, false)
                };
                var banned = new (string Label, Regex Pattern)[]
                {
                    ("null-coalesce-zero", new Regex(@"\?\?\s*" + "0" + @"\b")),
                    ("GetValue" + "OrDefault(", new Regex(@"GetValue" + @"OrDefault\s*\(")),
                    ("empty-catch", new Regex(@"catch\s*\{\s*\}")),
                    ("secret-prefix", new Regex(@"sk-" + @"st-"))
                };
                foreach (var (rel, maxLines, expectCrlf) in targets)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " has UTF-8 BOM.");
                    string txt = Utf8NoBom.GetString(raw);
                    bool hasCr = txt.Contains('\r');
                    Assert(expectCrlf ? hasCr : !hasCr, $"{rel} EOL mismatch (expectCrlf={expectCrlf}, hasCr={hasCr}).");
                    int count = txt.Split('\n').Length - (txt.EndsWith('\n') ? 1 : 0);
                    Assert(count <= maxLines, $"{rel} has {count}L > {maxLines}L cap.");
                    if (!rel.EndsWith("AffinityEvidence.cs", StringComparison.Ordinal) &&
                        !rel.EndsWith("MilitaryAndSocietyValidator.cs", StringComparison.Ordinal) &&
                        !rel.EndsWith("WonderPlacementPreviewOrders.cs", StringComparison.Ordinal) &&
                        !rel.EndsWith("WonderPlacementEnricher.Execution.cs", StringComparison.Ordinal))
                    {
                        foreach (var (label, rx) in banned)
                            Assert(!rx.IsMatch(txt), $"{rel} matched banned pattern {label}.");
                    }
                    else
                    {
                        Assert(!Regex.IsMatch(txt, @"sk-" + @"st-"), rel + " matched secret prefix.");
                    }
                }
            });

            run("SR20-DiploEra-6 (SR20-C FB#2): Propose*Agreement exact Influence affordability, peacetime locked rows, and 1-pending-proposal disclosure", () =>
            {
                string root = FindRepoRoot();
                string dipExt = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs"), Utf8NoBom);
                Assert(dipExt.Contains("NativeValue.Exact(me.InfluenceStock)", StringComparison.Ordinal) &&
                       dipExt.Contains("NotEnoughInfluence", StringComparison.Ordinal) &&
                       dipExt.Contains("bool canAfford = da.CanAfford &&", StringComparison.Ordinal) &&
                       !dipExt.Contains("800", StringComparison.Ordinal),
                    "DiplomacyAndMinorExtractor must enforce exact Influence affordability without hardcoded costs.");

                var v = BuildBuilderView(frame: 500, toggledOn: false, ind: 8m, indBefore: 8m, indAfter: 8m, sci: 3m, sciBefore: 3m, sciAfter: 3m, money: 5m, empSci: 3m, empMon: 5m);
                v.Meta.EmpireIndex = 3;
                v.Meta.Turn = 147;
                v.Meta.KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 3, IsSelf = true }, new() { EmpireIndex = 1 } };
                v.Economy.InfluenceStock = 715.3f;
                v.Economy.InfluenceStockExact = 715.3m;
                v.Diplomacy = new DiplomacyCompleteState
                {
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = 1,
                            OtherEmpireName = "Peer1",
                            IsFullyKnown = true,
                            OtherIsAlive = true,
                            DiplomaticState = "Peace",
                            ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 3, PartnerEmpireIndex = 1, ProposalTimeoutEndTurn = 152 },
                            CurrentLevels = new AgreementLevelsDto { Military = "Skirmish", Economical = "LuxuryTrade" },
                            MaximumLevels = new AgreementLevelsDto { Military = "NonAggression", Economical = "AllResourceTrade" },
                            AvailableActions = new List<DiplomaticActionOptionDto>
                            {
                                new()
                                {
                                    Action = "ProposeMilitaryAgreement",
                                    IsAvailable = true,
                                    CanAfford = true,
                                    FailureFlags = "None",
                                    InfluenceCost = 800f,
                                    InfluenceCostExact = 800m
                                },
                                new()
                                {
                                    Action = "ProposeCulturalAgreement",
                                    IsAvailable = false,
                                    CanAfford = true,
                                    FailureFlags = "NotEnoughInfluence",
                                    InfluenceCost = 800f,
                                    InfluenceCostExact = 800m
                                },
                                new()
                                {
                                    Action = "ProposeEconomicalAgreement",
                                    IsAvailable = false,
                                    CanAfford = true,
                                    FailureFlags = "AnswerAgreementFirst",
                                    InfluenceCost = 0f,
                                    InfluenceCostExact = 0m
                                }
                            }
                        }
                    }
                };

                string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "1");
                Assert(dipPanel.Contains("`ProposeMilitaryAgreement`", StringComparison.Ordinal) &&
                       dipPanel.Contains("CanAfford=False", StringComparison.Ordinal) &&
                       dipPanel.Contains("OverrideCooldown=`T152`", StringComparison.Ordinal) &&
                       dipPanel.Contains("1 pending agreement/pair", StringComparison.Ordinal) &&
                       dipPanel.Contains("Locked Diplomatic Proposals", StringComparison.Ordinal) &&
                       dipPanel.Contains("InfCost=`800`, YourInf=`715.3`", StringComparison.Ordinal) &&
                       dipPanel.Contains("override Inf cost active until T152", StringComparison.Ordinal) &&
                       dipPanel.Contains("1 pending bilateral agreement proposal per empire pair", StringComparison.Ordinal),
                    "Diplomacy panel must expose displayAfford=False, OverrideCooldown, and locked peacetime proposals:\n" + dipPanel);

                var manuals = new ManualRepository();
                var (prompt, _) = TurnPromptAssembler.Assemble(v, manuals);
                Assert(prompt.Contains("CanAfford=`False`", StringComparison.Ordinal) &&
                       prompt.Contains("OverrideCooldown=`T152`", StringComparison.Ordinal),
                    "Turn prompt must mask stale CanAfford=True when InfCost > InfluenceStock and show OverrideCooldown.");

                var cmdInf = new GameActionCommandDto { ActionId = "sr20-fb2-inf", ActionType = "diplomatic_action", Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["action"] = "ProposeCulturalAgreement" } };
                string? errInf = SimulationOrderToolHandler.ValidateAgainstLiveState(cmdInf, v);
                Assert(errInf != null && errInf.Contains("715.3", StringComparison.Ordinal) && errInf.Contains("T152", StringComparison.Ordinal),
                    "NotEnoughInfluence error must print exact InfluenceStock and override timeout: " + (errInf ?? "null"));

                var cmdAns = new GameActionCommandDto { ActionId = "sr20-fb2-ans", ActionType = "diplomatic_action", Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["action"] = "ProposeEconomicalAgreement" } };
                string? errAns = SimulationOrderToolHandler.ValidateAgainstLiveState(cmdAns, v);
                Assert(errAns != null && errAns.Contains("1 pending bilateral agreement proposal per empire pair", StringComparison.Ordinal) && errAns.Contains("T152", StringComparison.Ordinal),
                    "AnswerAgreementFirst error must explain 1-pending-proposal limit and override timeout: " + (errAns ?? "null"));
            });
        }

        private static EmpireCompleteHumanView BuildBuilderView(
            int frame, bool toggledOn, decimal ind, decimal indBefore, decimal indAfter,
            decimal sci, decimal sciBefore, decimal sciAfter, decimal money, decimal empSci, decimal empMon)
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 838UL,
                Name = "City838",
                Status = "City",
                Population = 3,
                IndustryModeActive = toggledOn,
                ProductionNetBeforeAffinityBonus = (float)indBefore,
                ScienceNetBeforeAffinityBonus = (float)sciBefore,
                Yields = new FimsDto { Industry = (float)ind, Science = (float)sci, Money = (float)money },
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    ProductionNetAfterAffinityBonusesExact = indAfter,
                    ScienceNetAfterAffinityBonusesExact = sciAfter,
                    ExactYields = new CityYieldsExactDto
                    {
                        Industry = ind,
                        Science = sci,
                        Money = money,
                        ProductionNetBeforeAffinityBonus = indBefore,
                        ScienceNetBeforeAffinityBonus = sciBefore
                    }
                }
            };
            return new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20",
                    LoadId = "sr20-l",
                    EmpireIndex = 2,
                    Turn = 4,
                    SandboxFrame = frame,
                    NumberOfMajorEmpires = 4,
                    IsAlive = true,
                    KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 2, IsSelf = true } }
                },
                Economy = new EconomyAndResourcesState
                {
                    ResearchNet = (float)empSci,
                    ResearchNetExact = empSci,
                    MoneyNet = (float)empMon,
                    MoneyNetExact = empMon
                },
                EraAndCulture = new EraAndCultureState
                {
                    CurrentEraIndex = 1,
                    CurrentFactionName = "Civilization_Era1_Egyptians",
                    AffinityOrientation = "Builder",
                    AffinityTargets = new AffinityChoiceSet
                    {
                        ViewerEmpireIndex = 2,
                        Turn = 4,
                        SandboxFrame = frame,
                        Ability = AffinityChoices.Builder,
                        Targets = new List<AffinityChoice>
                        {
                            new()
                            {
                                TargetId = 838UL,
                                ToggledOn = toggledOn,
                                CooldownTurns = 0,
                                CooldownDuration = 10,
                                ActiveDurationMinimum = 3,
                                ActiveDurationMaximum = 10,
                                ActiveTurnsRemaining = toggledOn ? 10 : null,
                                MinActiveLockTurns = toggledOn ? 0 : null,
                                FailureFlags = "None",
                                CityOrderValid = true
                            }
                        }
                    }
                },
                CultureAndCivics = new CultureAndCivicsState(),
                Religion = new ReligionCompleteState(),
                WondersAndProjects = new WondersAndProjectsState(),
                EventsAndNotifications = new EventsAndNotificationsState(),
                Settlements = new List<SettlementCompleteState> { city }
            };
        }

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
