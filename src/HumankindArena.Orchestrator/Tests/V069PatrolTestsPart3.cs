using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV069PatrolTestsPart3(Action<string, Action> Run)
    {
        Run("317. Match 6 Patrol #27 (FB#29): inspect_definition Annotates Unscaled Base vs GameSpeed-Scaled Status Duration & Repeatable_* Labels Base Speed", () =>
        {
            // Exact Match 6 Turn 90 E1 (Umayyad, Fast GameSpeedMultiplier=0.5) scenario:
            // inspect_definition(constructible, Repeatable_Food) returns GetConstructibleEffects unscaled "(10 Turn)"
            // while inspect_definition(status, Status_City_RepeatableFood) evaluates GameSpeedController.GetDurationWithGameSpeed = 5 turns.
            var vFast = BuildBaseEra1View();
            vFast.Meta.BridgeVersion = "0.6.9";
            vFast.Meta.Turn = 90;
            vFast.Meta.EmpireIndex = 1;
            vFast.Meta.GameSpeedMultiplier = 0.5f;

            var constructibleDto = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "constructible",
                DefinitionName = "Repeatable_Food",
                LocalizedName = "Feast",
                ViewerEmpireIndex = 1,
                Turn = 90,
                Source = "Engine",
                CacheStatus = "miss",
                EffectiveDurationTurns = -1,
                GameSpeedMultiplier = 0f,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new()
                    {
                        Context = "Constructible",
                        EngineSource = "GetConstructibleEffects(def, Zero)",
                        SimpleEffectLines = new List<string>
                        {
                            "Grants Feast status:",
                            "+20% Food (10 Turn)"
                        }
                    }
                }
            };

            // (a) Fast speed (x0.5): preserve static text. The multiplier alone cannot prove an applied duration.
            string fastOut = DefinitionInspectFormatter.FormatResult(constructibleDto, vFast);
            Assert(
                fastOut.Contains("Game-Speed Duration Scaling Note", StringComparison.Ordinal) &&
                fastOut.Contains("+20% Food (10 Turn)", StringComparison.Ordinal) &&
                fastOut.Contains("GameSpeedMultiplier=x0.5", StringComparison.Ordinal) &&
                !fastOut.Contains("turn(s)** applied", StringComparison.Ordinal) && !fastOut.Contains("`5`", StringComparison.Ordinal) &&
                fastOut.Contains("inspect_definition(definitionType=\"status\"", StringComparison.Ordinal),
                $"FB#29(a): Constructible card at x0.5 must preserve (10 Turn) and request the engine duration without inferring 5. Got:\n{fastOut}");

            // (b) Normal speed (x1.0): no redundant scaling note appended
            var vNormal = BuildBaseEra1View();
            vNormal.Meta.GameSpeedMultiplier = 1.0f;
            string normalOut = DefinitionInspectFormatter.FormatResult(constructibleDto, vNormal);
            Assert(
                !normalOut.Contains("Game-Speed Duration Scaling Note", StringComparison.Ordinal),
                $"FB#29(b): Normal 1.0x speed must NOT append redundant Game-Speed Duration Scaling Note. Got:\n{normalOut}");

            // (c) Status card already has EffectiveDurationTurns >= 0: never double-annotate with the constructible scaling note
            var statusDto = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "status",
                DefinitionName = "Status_City_RepeatableFood",
                LocalizedName = "Feast",
                ViewerEmpireIndex = 1,
                Turn = 90,
                Source = "Engine",
                EffectiveDurationTurns = 5,
                GameSpeedMultiplier = 0.5f,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new()
                    {
                        Context = "Status",
                        EngineSource = "GetStatusEffects(def, 5)",
                        SimpleEffectLines = new List<string> { "+20% Food (5 Turn)" }
                    }
                }
            };
            string statusOut = DefinitionInspectFormatter.FormatResult(statusDto, vFast);
            Assert(
                statusOut.Contains("Effective duration: 5 turn(s) (game-speed multiplier x0.5", StringComparison.Ordinal) &&
                !statusOut.Contains("Game-Speed Duration Scaling Note", StringComparison.Ordinal),
                $"FB#29(c): Status card must show Effective duration=5 and NOT double-append the constructible scaling note. Got:\n{statusOut}");

            // (d) LocalizationCore Repeatable_* fallback explicitly clarifies "[Normal-speed base; scaled by GameSpeed]"
            string? repDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Repeatable_Food");
            if (!string.IsNullOrEmpty(repDesc) && repDesc.Contains("Status_City_RepeatableFood", StringComparison.OrdinalIgnoreCase))
            {
                Assert(
                    repDesc.Contains("Normal-speed base; scaled by GameSpeed", StringComparison.OrdinalIgnoreCase) &&
                    !repDesc.Contains("(10t):", StringComparison.OrdinalIgnoreCase),
                    $"FB#29(d): Repeatable_Food description must clarify Normal-speed base duration is GameSpeed-scaled. Got: {repDesc}");
            }
        });

        Run("318. Match 6 Patrol #27 (FB#30): Mid-Turn Simultaneous Incoming Demand Alert, Live-Refresh Race Diagnostic & Diplomacy Panel Live Refresh", () =>
        {
            // Exact Match 6 Turn 90 E1 vs E2 simultaneous-turn race:
            // Turn 90 start: E1 has NO incoming demand from E2 and ProposeEconomicalAgreement is IsAvailable=True, CanAfford=True.
            // Mid-turn (8s later): E2 presses Demand#2 (UnderMyInfluence, Terr#9 "Alandarin"), locking ProposeEconomicalAgreement with OtherHasDemand.
            EmpireCompleteHumanView BuildT90View(bool e2PressedDemand)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 90;
                v.Meta.EmpireIndex = 1;
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 9, Name = "Alandarin", OwnerEmpireIndex = 1, SettlementStatus = "City" }
                };
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Aztecs",
                        OtherFactionName = "Civilization_Era3_Aztecs",
                        DiplomaticState = "Peace",
                        IsAtWar = false,
                        MyWarSupport = 26,
                        TheirWarSupport = e2PressedDemand ? 80 : 65,
                        ActiveAgreements = "ForbidNewTrade, OpenBorder, NonAggression, ShareMaps",
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new()
                            {
                                Action = "ProposeEconomicalAgreement",
                                IsAvailable = !e2PressedDemand,
                                CanAfford = true,
                                FailureFlags = e2PressedDemand ? "OtherHasDemand" : "None",
                                DestinationState = "Peace"
                            },
                            new()
                            {
                                Action = "AcceptDemands",
                                IsAvailable = e2PressedDemand,
                                CanAfford = true,
                                FailureFlags = e2PressedDemand ? "None" : "OtherHasNoDemand",
                                DestinationState = "Peace"
                            },
                            new()
                            {
                                Action = "RefuseDemands",
                                IsAvailable = e2PressedDemand,
                                CanAfford = true,
                                FailureFlags = e2PressedDemand ? "None" : "OtherHasNoDemand",
                                DestinationState = "Peace"
                            },
                            new()
                            {
                                Action = "StallForTime",
                                IsAvailable = e2PressedDemand,
                                CanAfford = true,
                                FailureFlags = e2PressedDemand ? "None" : "OtherHasNoDemand",
                                DestinationState = "Peace"
                            }
                        }
                    }
                };
                if (e2PressedDemand)
                {
                    v.Diplomacy.Demands = new List<DemandDto>
                    {
                        new()
                        {
                            Index = 2,
                            InitiatorEmpireIndex = 2,
                            TargetEmpireIndex = 1,
                            GrievanceType = "UnderMyInfluence",
                            Status = "Valid",
                            TargetTerritoryIndex = 9,
                            TargetGainType = "Territory",
                            WarScoreCost = 10f,
                            TurnCreated = 90
                        }
                    };
                }
                return v;
            }

            var before = BuildT90View(e2PressedDemand: false);
            var after = BuildT90View(e2PressedDemand: true);

            // (a) Mid-turn simultaneous alert fires once with exact Demand#2 + GrievanceType + Territory + OtherHasDemand
            var ctx = new ToolSessionContext(90, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(before);
            string alert1 = ctx.BuildSimultaneousMidTurnAlertIfChanged(after);
            string alert2 = ctx.BuildSimultaneousMidTurnAlertIfChanged(after);
            Assert(
                alert1.Contains("[LIVE SIMULTANEOUS-TURN INCOMING DEMAND ALERT]", StringComparison.Ordinal) &&
                alert1.Contains("Demand#2", StringComparison.Ordinal) &&
                alert1.Contains("UnderMyInfluence", StringComparison.Ordinal) &&
                alert1.Contains("Alandarin", StringComparison.Ordinal) &&
                alert1.Contains("OtherHasDemand", StringComparison.Ordinal),
                $"FB#30(a): Mid-turn incoming demand alert must report Demand#2, UnderMyInfluence, Alandarin, and OtherHasDemand. Got:\n{alert1}");
            Assert(
                string.IsNullOrEmpty(alert2),
                $"FB#30(a): Mid-turn incoming demand alert must be idempotent on repeated checks. Got:\n{alert2}");

            // (b) LiveFailureRefresh race diagnostic explains that ProposeEconomicalAgreement WAS available at turn start
            var propCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2",
                    ["action"] = "ProposeEconomicalAgreement"
                }
            };
            string raceNote = SimulationOrderToolHandler.FormatSimultaneousDiplomaticChangeNote(propCmd, before, after);
            Assert(
                raceNote.Contains("Simultaneous-Turn Mid-Turn Change", StringComparison.Ordinal) &&
                raceNote.Contains("WAS available at turn-start HUD capture", StringComparison.Ordinal) &&
                raceNote.Contains("Demand#2", StringComparison.Ordinal) &&
                raceNote.Contains("UnderMyInfluence", StringComparison.Ordinal) &&
                raceNote.Contains("Alandarin", StringComparison.Ordinal) &&
                raceNote.Contains("OtherHasDemand", StringComparison.Ordinal),
                $"FB#30(b): LiveFailureRefresh delta note must explain simultaneous mid-turn demand arrival. Got:\n{raceNote}");

            // (c) Validator on live post-demand state quotes concrete blocking Demand#2 details alongside OtherHasDemand rules
            string? liveErr = SimulationOrderToolHandler.ValidateAgainstLiveState(propCmd, after);
            Assert(
                !string.IsNullOrEmpty(liveErr) &&
                liveErr!.Contains("OtherHasDemand", StringComparison.Ordinal) &&
                liveErr.Contains("Demand#2", StringComparison.Ordinal) &&
                liveErr.Contains("UnderMyInfluence", StringComparison.Ordinal) &&
                liveErr.Contains("Alandarin", StringComparison.Ordinal),
                $"FB#30(c): OtherHasDemand validator must quote exact blocking Demand#2 details. Got:\n{liveErr}");

            // (d) view_panel(tab="diplomacy") triggers pre-read live refresh even at Peace whenever any Major Empire is met
            var dipRead = new List<LlmToolCall>
            {
                new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"diplomacy\",\"targetId\":\"2\"}" }
            };
            var econRead = new List<LlmToolCall>
            {
                new() { Id = "c2", Name = "view_panel", ArgumentsJson = "{\"tab\":\"economy\"}" }
            };
            Assert(
                EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(before, dipRead),
                "FB#30(d): view_panel(tab=\"diplomacy\") must refresh live state at Peace when Major Empires are met.");
            Assert(
                EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(before, econRead),
                "FB#30(d): The economy changes during peace. Refresh its panel even when no armies are present.");
        });

        Run("319. Match 6 Patrol #27 (FB#31): IL-Verified StallForTime Semantics Across Diplomacy Panel, [L2.9], Diff Verifier, Validator & Ch.04 Manual", () =>
        {
            EmpireCompleteHumanView BuildStallView(bool alreadyStalled)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 91;
                v.Meta.EmpireIndex = 1;
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 9, Name = "Alandarin", OwnerEmpireIndex = 1, SettlementStatus = "City" }
                };
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Aztecs",
                        OtherFactionName = "Civilization_Era3_Aztecs",
                        DiplomaticState = "Peace",
                        MyWarSupport = 26,
                        TheirWarSupport = 80,
                        ActiveAgreements = "ForbidNewTrade, OpenBorder",
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None", MyWarSupportGain = 10, OtherWarSupportGain = 0 },
                            new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None", MyWarSupportGain = 0, OtherWarSupportGain = 10 },
                            new()
                            {
                                Action = "StallForTime",
                                IsAvailable = !alreadyStalled,
                                CanAfford = true,
                                FailureFlags = alreadyStalled ? "AlreadyStalling" : "None",
                                MyWarSupportGain = 0,
                                OtherWarSupportGain = 0
                            },
                            new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "OtherHasDemand" }
                        }
                    }
                };
                v.Diplomacy.Demands = new List<DemandDto>
                {
                    new()
                    {
                        Index = 2,
                        InitiatorEmpireIndex = 2,
                        TargetEmpireIndex = 1,
                        GrievanceType = "UnderMyInfluence",
                        Status = "Valid",
                        TargetTerritoryIndex = 9,
                        TargetGainType = "Territory",
                        WarScoreCost = 10f,
                        TurnCreated = 90
                    }
                };
                return v;
            }

            var beforeStall = BuildStallView(alreadyStalled: false);
            var afterStall = BuildStallView(alreadyStalled: true);

            // Only the current button and observed restrictions belong in a live state panel.
            string dipBefore = EnginePanelInspector.InspectPanel(beforeStall, "diplomacy", "2");
            var (promptBefore, _) = TurnPromptAssembler.Assemble(beforeStall, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            foreach (string surface in new[] { dipBefore, promptBefore })
            {
                Assert(surface.Contains("`StallForTime` is currently available",StringComparison.Ordinal) &&
                    !surface.Contains("`0` War Support", StringComparison.Ordinal) &&
                    !surface.Contains("no turn timer or war immunity", StringComparison.Ordinal),
                    "An embassy preview must not assume costs or support deltas.");
            }

            // (b) Post-stall state detection (AlreadyStalling) surfaced in panel and validator
            Assert(!EnginePanelInspector.IsIncomingDemandAlreadyStalled(beforeStall.Diplomacy.MajorRelations[0]),
                "FB#31(b): Pre-stall relation must not report AlreadyStalling.");
            Assert(EnginePanelInspector.IsIncomingDemandAlreadyStalled(afterStall.Diplomacy.MajorRelations[0]),
                "FB#31(b): Post-stall relation must detect AlreadyStalling.");
            string dipAfter = EnginePanelInspector.InspectPanel(afterStall, "diplomacy", "2");
            Assert(
                dipAfter.Contains("[Stalled: `AlreadyStalling`]", StringComparison.Ordinal) &&
                dipAfter.Contains("`AcceptDemands`/`RefuseDemands` remain callable", StringComparison.Ordinal),
                $"FB#31(b): Post-stall diplomacy panel must show [Stalled: AlreadyStalling] & callable Accept/Refuse. Got:\n{dipAfter}");

            var stallCmd = new GameActionCommandDto
            {
                ActionId = "stall_fb31",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "StallForTime" }
            };
            string? retryErr = SimulationOrderToolHandler.ValidateAgainstLiveState(stallCmd, afterStall);
            Assert(
                !string.IsNullOrEmpty(retryErr) &&
                retryErr!.Contains("AlreadyStalling", StringComparison.Ordinal) &&
                retryErr.Contains("one-time per crisis", StringComparison.Ordinal) &&
                retryErr.Contains("AcceptDemands`/`RefuseDemands` still callable", StringComparison.Ordinal),
                $"FB#31(b): Retry StallForTime validator must explain AlreadyStalling clearly. Got:\n{retryErr}");

            // (c) Report the observed native flag and retained status without a fabricated delta.
            var bridgeOk = new GameActionResultDto { ActionType = "diplomatic_action", Succeeded = true, OrderResponse = "Valid" };
            var (ok, diffMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, stallCmd, bridgeOk, beforeStall, afterStall);
            Assert(
                ok &&
                !diffMsg.Contains("HasStalled=True", StringComparison.Ordinal) &&
                diffMsg.Contains("Status=Valid", StringComparison.Ordinal) &&
                !diffMsg.Contains("0` War Support delta", StringComparison.Ordinal) &&
                !diffMsg.Contains("no turn timer or war immunity", StringComparison.Ordinal) &&
                diffMsg.Contains("AlreadyStalling", StringComparison.Ordinal),
                $"FB#31(c) The receipt must report only observed results. Got:\n{diffMsg}");

            // (d) Ch. 04 manual documents IL-verified StallForTime mechanics AND obeys <= 900 chars/line hygiene
            string ch04Path = Path.Combine(TestProjectRoot, "manuals", "04_diplomacy_grievances_and_war_support.md");
            Assert(File.Exists(ch04Path), $"FB#31(d): Missing {ch04Path}");
            string[] ch04Lines = File.ReadAllLines(ch04Path);
            string ch04All = string.Join("\n", ch04Lines);
            Assert(
                ch04All.Contains("StallForTime", StringComparison.Ordinal) &&
                ch04All.Contains("HasStalled=True", StringComparison.Ordinal) &&
                ch04All.Contains("AlreadyStalling", StringComparison.Ordinal) &&
                ch04All.Contains("NO fixed turn timer", StringComparison.Ordinal) &&
                ch04All.Contains("PendingDemand", StringComparison.Ordinal),
                "FB#31(d): manuals/04_diplomacy_grievances_and_war_support.md must document IL-verified StallForTime mechanics.");
            int maxLineLen = ch04Lines.Length == 0 ? 0 : ch04Lines.Max(l => l.Length);
            Assert(
                maxLineLen <= 900,
                $"FB#31(d): manuals/04 line length exceeded 900 chars (max={maxLineLen}).");
        });

        Run("320. Match 6 Patrol #27 (FB#32): Pre-Claim Wonder Placement Names Owning Own City & Candidate Coords Across Wonders Panel, [L2.8] & map_city (Zero FoW Leak)", () =>
        {
            WonderPlacementEnricher.ClearCacheForTesting();
            try
            {
                // Exact Match 6 Turn 96 E1 (PolishKingdom) Taj Mahal scenario:
                // Memphis (cityId=815, Terr#28) has 0 river hexes, while Tik'al (cityId=1314, Terr#33) holds the sole valid river hex (37,31).
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 96;
                v.Meta.EmpireIndex = 1;
                v.Meta.WorldWidth = 60;
                v.Meta.WorldHeight = 40;
                v.EraAndCulture.CurrentEraIndex = 4;
                v.Economy.InfluenceStock = 2500f;

                int memphisTile = 20 * 60 + 20;
                int tikalCenterTile = 30 * 60 + 36;
                int tikalRiverTile = 31 * 60 + 37; // (37,31) in Terr#33

                v.Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 815,
                        Name = "Memphis",
                        Status = "City",
                        IsCapital = true,
                        Column = 20,
                        Row = 20,
                        TileIndex = memphisTile,
                        MainTerritoryIndex = 28,
                        AttachedTerritoryIndices = new List<int> { 28 },
                        Population = 10,
                        PopulationLimit = 14
                    },
                    new()
                    {
                        SettlementGuid = 1314,
                        Name = "Tik'al",
                        Status = "City",
                        Column = 36,
                        Row = 30,
                        TileIndex = tikalCenterTile,
                        MainTerritoryIndex = 33,
                        AttachedTerritoryIndices = new List<int> { 33 },
                        Population = 6,
                        PopulationLimit = 10
                    }
                };
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 28, Name = "MemphisTerr", OwnerEmpireIndex = 1, SettlementStatus = "City" },
                    new() { TerritoryIndex = 33, Name = "TikalTerr", OwnerEmpireIndex = 1, SettlementStatus = "City" }
                };
                v.Map.ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = memphisTile + 1, Column = 21, Row = 20, TerritoryIndex = 28, TerrainType = "Plains", HasRiver = false, IsWater = false, NodeFlags = "Stoppable" },
                    new() { TileIndex = tikalRiverTile, Column = 37, Row = 31, TerritoryIndex = 33, TerrainType = "Grassland", HasRiver = true, IsWater = false, NodeFlags = "Stoppable" }
                };

                var taj = new ArtificialWonderDto
                {
                    DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal",
                    LocalizedName = "Taj Mahal",
                    EraIndex = 4,
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = -1,
                    CanClaimNow = true,
                    ClaimFailureFlags = "None",
                    WonderInfluenceThreshold = 2050f,
                    EngineProductionCost = 5040f,
                    IsEngineProductionCostExact = true,
                    ProductionCostSource = "EngineDefCost",
                    FameOnFirstCompletion = 100f,
                    FameSource = "FirstOwnerAddFame",
                    RequiresRiver = true,
                    PlacementRequirements = "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex; River hex required; No resource deposit",
                    TerrainRequirementSummary = "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex; River hex required; No resource deposit"
                };
                v.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto> { taj };
                v.WondersAndProjects.WonderClaimInfluenceThreshold = 2050f;

                // Apply engine WonderPlacementPreviewDto (including a hypothetical foreign settlement entry 9999 to verify strict viewer-owned filtering!)
                var preview = new WonderPlacementPreviewDto
                {
                    Succeeded = true,
                    DefinitionName = taj.DefinitionName,
                    EmpireIndex = 1,
                    ValidTileCount = 1,
                    ValidTileIndices = new List<int> { tikalRiverTile },
                    ValidTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = tikalRiverTile, Column = 37, Row = 31, TerritoryIndex = 33 }
                    },
                    PerSettlement = new List<WonderPlacementSiteDto>
                    {
                        new() { SettlementGuid = 815, SettlementName = "Memphis", ValidTileCount = 0, ValidTileIndices = new List<int>() },
                        new() { SettlementGuid = 1314, SettlementName = "Tik'al", ValidTileCount = 1, ValidTileIndices = new List<int> { tikalRiverTile } },
                        new() { SettlementGuid = 9999, SettlementName = "ForeignSecretCity", ValidTileCount = 2, ValidTileIndices = new List<int> { 100 } }
                    }
                };
                Assert(WonderPlacementEnricher.ApplyPreviewResult(taj, preview, turn: 96),
                    "FB#32: ApplyPreviewResult must succeed and populate ValidPlacementSiteCount/CityCount + registry.");

                // (a) Wonders panel names Tik'al (cityId=1314) + (37,31)[Terr#33] AND never leaks foreign 9999!
                string wondersPanel = EnginePanelInspector.InspectPanel(v, "wonders", null);
                Assert(
                    wondersPanel.Contains("EligibleOwnCities=[Tik'al (`cityId=1314`, 1 site: (37,31)[Terr#33])]", StringComparison.Ordinal) &&
                    !wondersPanel.Contains("ForeignSecretCity", StringComparison.Ordinal),
                    $"FB#32(a): Wonders panel must name own city Tik'al (cityId=1314, (37,31)[Terr#33]) and filter foreign settlements. Got:\n{wondersPanel}");

                // (b) [L2.8] prompt row includes EligibleOwnCities right inside PlacementPreCheck=READY(...)
                var (prompt, _) = TurnPromptAssembler.Assemble(v, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
                Assert(
                    prompt.Contains("EligibleOwnCities: Tik'al (`cityId=1314`, 1 site: (37,31)[Terr#33])", StringComparison.Ordinal) &&
                    !prompt.Contains("ForeignSecretCity", StringComparison.Ordinal),
                    $"FB#32(b): [L2.8] prompt must identify Tik'al (cityId=1314, (37,31)[Terr#33]) before claim_wonder.");

                // (c) map_city on Memphis (cityId=815, 0 local river hexes) immediately directs player to Tik'al (cityId=1314) @ (37,31)
                string memphisMap = LiveMapDatabase.ExecuteMapCity(v, "815", "Taj Mahal");
                Assert(
                    memphisMap.Contains("HasMatchingOwnHex=False", StringComparison.Ordinal) &&
                    memphisMap.Contains("Empire-Wide Eligible Own City & Candidate Site(s) (Pre-Claim)", StringComparison.Ordinal) &&
                    memphisMap.Contains("Tik'al (`cityId=1314`, 1 site: (37,31)[Terr#33])", StringComparison.Ordinal) &&
                    memphisMap.Contains("city_queue(cityId=\"1314\", op=\"start_shared\", item=\"Extension_ArtificialWonder_Era4_TajMahal\", x=37, y=31)", StringComparison.Ordinal) &&
                    !memphisMap.Contains("ForeignSecretCity", StringComparison.Ordinal),
                    $"FB#32(c): map_city on Memphis with 0 local sites must point directly to Tik'al (cityId=1314) @ (37,31). Got:\n{memphisMap}");

                // (d) Fallback without registry (cached DTO only): map_city on Memphis STILL scans viewer's OTHER own cities and locates Tik'al (37,31)!
                WonderPlacementSiteRegistry.ClearAllForTesting();
                string memphisFallback = LiveMapDatabase.ExecuteMapCity(v, "815", "Taj Mahal");
                Assert(
                    memphisFallback.Contains("Empire-Wide Eligible Own City & Candidate Site(s) (Pre-Claim)", StringComparison.Ordinal) &&
                    memphisFallback.Contains("Tik'al", StringComparison.Ordinal) &&
                    memphisFallback.Contains("cityId=1314", StringComparison.Ordinal) &&
                    memphisFallback.Contains("(37,31)[Terr#33]", StringComparison.Ordinal),
                    $"FB#32(d): Even without registry cache, map_city on Memphis must identify matching explored own-territory hex in Tik'al (37,31). Got:\n{memphisFallback}");
            }
            finally
            {
                WonderPlacementEnricher.ClearCacheForTesting();
            }
        });

        Run("321. Match 6 Patrol #27 (FB#33): Historical-First Continuation Budget, Current-Round Water-Filling, Full-Cap BuildToolSummary & Compact/Paged City Catalogs", () =>
        {
            // (a) Historical-first pre-pass: when older rounds' tool results + reasoning push continuation >80K,
            //     compact ONLY older rounds first so a freshly returned 11K view_panel(cities, "1585:infra") stays 100% UNTRUNCATED!
            var histMsgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn prompt" }
            };
            for (int r = 0; r < 6; r++)
            {
                histMsgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    ReasoningContent = new string('R', 8_000),
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"old_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" } }
                });
                histMsgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"old_{r}",
                    Name = "view_panel",
                    Content = $"old-round-{r}\n" + new string('O', 9_000)
                });
            }
            string freshInfra = "## Settlements & Full Build Catalogs (1) [Filter=infra]\n" + new string('I', 11_400);
            histMsgs.Add(new LlmChatMessage
            {
                Role = "assistant",
                ReasoningContent = new string('N', 6_000),
                ToolCalls = new List<LlmToolCall> { new() { Id = "fresh_1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"targetId\":\"1585:infra\"}" } }
            });
            histMsgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = "fresh_1", Name = "view_panel", Content = freshInfra });

            var histMetrics = ContinuationPromptBudget.Apply(histMsgs);
            Assert(histMetrics.RawChars > 80_000 && histMetrics.Chars <= 80_000,
                $"FB#33(a): Continuation must compact from >80K to <=80K (raw={histMetrics.RawChars}, final={histMetrics.Chars}).");
            Assert(histMsgs[^1].Content == freshInfra,
                $"FB#33(a): Fresh current-round 11.4K view_panel(infra) must remain 100% UNCOMPACTED when compacting older rounds suffices (got {histMsgs[^1].Content?.Length} chars).");

            // (b) Current-round water-filling: 3x 18K parallel :catalog calls + 1 small 600-char map_route in ONE round
            //     must NOT throw away 32K of headroom by chopping each catalog to 4.2K — water-filling keeps small intact
            //     and preserves ~18K (or full fair share >14K) per catalog!
            var parallelMsgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn prompt" },
                new() { Role = "assistant", ReasoningContent = new string('R', 12_000), ToolCalls = new List<LlmToolCall> { new() { Id = "p0", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" } } },
                new() { Role = "tool", ToolCallId = "p0", Name = "view_panel", Content = new string('X', 25_000) },
                new()
                {
                    Role = "assistant",
                    ReasoningContent = new string('L', 15_000),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"targetId\":\"1585:catalog\"}" },
                        new() { Id = "c2", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"targetId\":\"1831:catalog\"}" },
                        new() { Id = "c3", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"targetId\":\"2168:catalog\"}" },
                        new() { Id = "c4", Name = "map_route", ArgumentsJson = "{\"armyId\":\"914\",\"x\":0,\"y\":5}" }
                    }
                }
            };
            string MakeBigCatalog(string cityId) =>
                $"## Settlements & Full Build Catalogs (1) [Filter=catalog]\n" +
                string.Join("\n", Enumerable.Range(1, 140).Select(i => $"  - Infra_{cityId}_{i:D2} | Cost=`{100 + i * 10}` Ind (`1` turns), Buyout=`{350 + i * 20}` Money | EngineGain=`+{i} Industry`"));
            string big1 = MakeBigCatalog("1585");
            string big2 = MakeBigCatalog("1831");
            string big3 = MakeBigCatalog("2168");
            string smallRoute = "Route preview: 2 steps (0,5) clear." + new string(' ', 500);
            parallelMsgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = "c1", Name = "view_panel", Content = big1 });
            parallelMsgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = "c2", Name = "view_panel", Content = big2 });
            parallelMsgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = "c3", Name = "view_panel", Content = big3 });
            parallelMsgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = "c4", Name = "map_route", Content = smallRoute });

            var parMetrics = ContinuationPromptBudget.Apply(parallelMsgs);
            Assert(parMetrics.Chars <= 80_000, $"FB#33(b): Water-filled parallel batch must stay <=80K (got {parMetrics.Chars}).");
            Assert(parallelMsgs[^1].Content == smallRoute, "FB#33(b): Small sibling map_route in parallel batch must stay untouched.");
            Assert((parallelMsgs[^2].Content?.Length ?? 0) >= 12_000 &&
                   (parallelMsgs[^3].Content?.Length ?? 0) >= 12_000 &&
                   (parallelMsgs[^4].Content?.Length ?? 0) >= 12_000,
                $"FB#33(b): Water-filling must preserve >=12,000 chars/catalog instead of wasting 32K headroom at ~4.2K (got {parallelMsgs[^4].Content?.Length}, {parallelMsgs[^3].Content?.Length}, {parallelMsgs[^2].Content?.Length}).");

            // (c) BuildToolSummary utilizes ~95%+ of cap when no tail critical lines exist (instead of wasting 40% at 0.6*cap)
            string cleanPayload = "## Settlements & Full Build Catalogs (1) [Filter=infra]\n" +
                                  string.Join("\n", Enumerable.Range(1, 100).Select(i => $"  - Item_{i:D2} | Cost=`100` Ind (`1` turns), Buyout=`350` Money | EngineGain=`+{i} Food`"));
            string sum6000 = ContinuationPromptBudget.BuildToolSummary(cleanPayload, 6_000, "view_panel");
            Assert(sum6000.Length >= 5_400 && sum6000.Length <= 6_000,
                $"FB#33(c): BuildToolSummary(6000) without critical lines must use >=90% of cap (got {sum6000.Length} chars).");
            Assert(sum6000.Contains(":compact", StringComparison.Ordinal),
                $"FB#33(c): Cities panel compaction pointer must mention :compact. Got:\n{sum6000[^240..]}");

            // (d) view_panel(cities, "<cityId>:infra:compact") & "<cityId>:infra:p1" / ":p2" enumerate all Era 5 infras concisely without lore bloat
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 98;
            v.Meta.EmpireIndex = 3;
            v.Settlements[0].SettlementGuid = 1585;
            v.Settlements[0].Name = "Athênai";
            v.Settlements[0].Yields.Industry = 260f;
            v.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>();
            string[] realInfras =
            {
                "Infrastructure_Food_Family01_01", "Infrastructure_Food_Family03_01", "Infrastructure_Harbour_Family01_01",
                "Infrastructure_Harbour_Family02_01", "Infrastructure_Industry_Family00_01", "Infrastructure_Industry_Family01_01",
                "Infrastructure_Industry_Family02_01", "Infrastructure_Industry_Family03_01", "Infrastructure_Industry_Family05_01",
                "Infrastructure_PublicOrder_Family01_01", "Infrastructure_PublicOrder_Family02_02", "Infrastructure_PublicOrder_Family03_01",
                "Infrastructure_PublicOrder_Family04_01", "Infrastructure_Science_Family01_01", "Infrastructure_Science_Family02_01",
                "Infrastructure_Science_Family03_01", "Infrastructure_Science_Family04_01", "Infrastructure_Money_Family05_01"
            };
            for (int i = 0; i < realInfras.Length; i++)
            {
                v.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = realInfras[i],
                    LocalizedName = realInfras[i],
                    Category = "Infrastructure",
                    IsAvailable = true,
                    ProductionCost = 100f + i * 25f,
                    ExactTurnsToBuild = 1,
                    BuyoutWithMoneyCost = 350f + i * 80f,
                    ImmediateCityGainLines = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "Industry", Gain = 4f + i }
                    }
                });
            }

            string stdInfra = EnginePanelInspector.InspectPanel(v, "cities", "1585:infra");
            string cmpInfra = EnginePanelInspector.InspectPanel(v, "cities", "1585:infra:compact");
            string page1 = EnginePanelInspector.InspectPanel(v, "cities", "1585:infra:compact:p1");
            string page2 = EnginePanelInspector.InspectPanel(v, "cities", "1585:infra:compact:p2");

            Assert(cmpInfra.Contains("[Filter=infra:compact]", StringComparison.Ordinal) &&
                   cmpInfra.Contains("Compact Build Catalog", StringComparison.Ordinal) &&
                   cmpInfra.Contains("EngineGain=`+4 Industry`", StringComparison.Ordinal) &&
                   cmpInfra.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal) &&
                   cmpInfra.Length < stdInfra.Length,
                $"FB#33(d): :infra:compact must keep all 18 items with costs/EngineGain while being strictly shorter than standard :infra (compact={cmpInfra.Length}, std={stdInfra.Length}).");
            Assert(page1.Contains("Page 1/2", StringComparison.Ordinal) &&
                   page1.Contains("1585:infra:compact:p2", StringComparison.Ordinal) &&
                   page1.Contains("Infrastructure_Food_Family01_01", StringComparison.Ordinal) &&
                   !page1.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal) &&
                   page2.Contains("Page 2/2", StringComparison.Ordinal) &&
                   page2.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                $"FB#33(d): :p1/:p2 paging must deterministically slice all 18 items cleanly.\nP1:\n{page1}\nP2:\n{page2}");
        });

        Run("322. Match 6 Patrol #27 (HIGH FB#34): move_army Sanitizer Never Silently Snaps ClosedBorder/Naval Dest to DeepWater + CoastalVessel DeepWater Diagnostics", () =>
        {
            // Exact Match 6 Turn 107 E1 Cog 2392 scenario:
            // Army 2392 (Cog, CoastalVessel, CanLostAtSea=true, IsTrespassing=true) at (28,40) in E2 ClosedBorder Terr#32.
            // Destination (27,39) [tileIndex=2991] is E2 ClosedBorder CoastalWater (legal Trespassing move per map_route).
            // Nearby (27,41) [tileIndex=3143] is Unclaimed DeepWater Ocean (where legacy SanitizeMoveArmy silently hijacked it!).
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 107;
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 76;
            v.Meta.WorldHeight = 43;

            int originTile = 40 * 76 + 28; // 3068 (28,40)
            int destShallow = 39 * 76 + 27; // 2991 (27,39)
            int oceanTile = 41 * 76 + 27;   // 3143 (27,41)

            var cog = new ArmyCompleteState
            {
                ArmyGuid = 2392,
                OwnerEmpireIndex = 1,
                Column = 28,
                Row = 40,
                TileIndex = originTile,
                TerritoryIndex = 32,
                MovementSpeed = 4f,
                IsOnWater = true,
                CanMoveOnWater = true,
                CanLostAtSea = true,
                SpawnType = "Maritime",
                IsTrespassing = true,
                AvailableUnitTags = new List<string> { "Seafaring:EveryUnit", "CannotTargetLand:EveryUnit", "CoastalVessel:EveryUnit" },
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 2393, DefinitionName = "NavalUnit_Era3_Common_Cog", LocalizedName = "Cog", MovementRatio = 1f, NavalSpeed = 4f }
                }
            };
            v.Military.OwnArmies = new List<ArmyCompleteState> { cog };
            v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new() { OtherEmpireIndex = 2, DiplomaticState = "Peace", ActiveAgreements = "Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition" }
            };
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 30, Name = "Kaffaljidhma", OwnerEmpireIndex = 2, SettlementStatus = "City" },
                new() { TerritoryIndex = 32, Name = "Parumleo", OwnerEmpireIndex = 2, SettlementStatus = "City" },
                new() { TerritoryIndex = 48, Name = "ArcticOcean", OwnerEmpireIndex = -1, SettlementStatus = "Unclaimed" }
            };
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = originTile, Column = 28, Row = 40, TerritoryIndex = 32, TerrainType = "TerrainType_CoastalWater", MovementType = "ShallowWater", IsWater = true, NodeFlags = "CanGoThrough, Stoppable, WaterNode" },
                new() { TileIndex = destShallow, Column = 27, Row = 39, TerritoryIndex = 30, TerrainType = "TerrainType_CoastalWater", MovementType = "ShallowWater", IsWater = true, NodeFlags = "CanGoThrough, Stoppable, WaterNode" },
                new() { TileIndex = oceanTile, Column = 27, Row = 41, TerritoryIndex = 48, TerrainType = "TerrainType_Ocean", MovementType = "DeepWater", IsWater = true, NodeFlags = "CanGoThrough, Stoppable, WaterNode" }
            };

            // (a) Translate + SanitizeBatch for move_army(2392, 27, 39) MUST preserve tileIndex=2991 verbatim (NEVER snap to 3143!)
            var (tErr, moveCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mv_fb34", "move_army", new Dictionary<string, string> { ["armyId"] = "2392", ["x"] = "27", ["y"] = "39", ["maxTurns"]="2" }, v);
            Assert(tErr == null && moveCmd != null && moveCmd.Parameters["tileIndex"] == destShallow.ToString(),
                $"FB#34(a): move_army(27,39) must translate to tileIndex={destShallow}. Err={tErr}");

            var (sanitized, preNotes) = CommandPreFlightSanitizer.SanitizeBatch(v, new List<GameActionCommandDto> { moveCmd! });
            Assert(sanitized.Count == 1 && sanitized[0].Parameters["tileIndex"] == destShallow.ToString(),
                $"FB#34(a): SanitizeMoveArmy must NEVER hijack (27,39) [tileIndex={destShallow}] to DeepWater (27,41) [tileIndex={oceanTile}]! Got count={sanitized.Count}, tile={sanitized.FirstOrDefault()?.Parameters.GetValueOrDefault("tileIndex")}, notes={string.Join("; ", preNotes)}");

            // (b) Same-hex no-op and locked army are still cleanly filtered
            var (_, sameHexCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mv_same", "move_army", new Dictionary<string, string> { ["armyId"] = "2392", ["x"] = "28", ["y"] = "40", ["maxTurns"]="2" }, v);
            var (sanSame, sameNotes) = CommandPreFlightSanitizer.SanitizeBatch(v, new List<GameActionCommandDto> { sameHexCmd! });
            Assert(sanSame.Count==1 && sanSame[0].Parameters["tileIndex"]==originTile.ToString() &&
                sanSame[0].Parameters["maxTurns"]=="2","A transport check changed the requested tile or horizon.");
            cog.IsLocked=true;
            var (sanLocked,_)=CommandPreFlightSanitizer.SanitizeBatch(v,[moveCmd!]);
            Assert(sanLocked.Count==1 && sanLocked[0].Parameters["tileIndex"]==destShallow.ToString(),
                "The live player cursor determines movement. Keep the original command intact.");
            cog.IsLocked = false;

            // (c) EnhanceBridgeError on DeepWater failure echoes human-readable Dest=(27,41) AND CoastalVessel/DeepWater note
            var oceanCmd = new GameActionCommandDto
            {
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "2392", ["tileIndex"] = oceanTile.ToString() }
            };
            string errOut = SimulationOrderToolHandler.EnhanceBridgeError(
                oceanCmd,
                $"Pathfinding failed to tileIndex={oceanTile} (status=Fail, steps=0): route blocked.",
                v);
            Assert(
                errOut.Contains("Dest=`(27,41)`", StringComparison.Ordinal) &&
                errOut.Contains("Coastal Hull / DeepWater Note", StringComparison.Ordinal) &&
                errOut.Contains("CoastalVessel", StringComparison.Ordinal),
                $"FB#34(c): move_army pathfind error must display Dest=(27,41) and CoastalVessel/DeepWater note. Got:\n{errOut}");

            // (d) map_route BLOCKED on DeepWater Ocean (27,41) also surfaces Coastal Hull / DeepWater Blocker clearly
            string blockedRoute = LiveMapDatabase.FormatRoutePreview(
                v, cog, 27, 41,
                new RoutePreviewResponseDto
                {
                    Succeeded = false,
                    Message = $"Pathfinding failed to tileIndex={oceanTile} (status=Fail, steps=0): route blocked."
                });
            Assert(
                blockedRoute.Contains("Coastal Hull / DeepWater Blocker", StringComparison.Ordinal) &&
                blockedRoute.Contains("(27,41)", StringComparison.Ordinal),
                $"FB#34(d): map_route BLOCKED on DeepWater Ocean for CoastalVessel must explain Coastal Hull / DeepWater Blocker. Got:\n{blockedRoute}");
        });
    }
}
