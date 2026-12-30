using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV069PatrolTestsPart2(Action<string, Action> Run)
    {
        Run("308. V069 Patrol #157 (FB#18): inspect_definition(status) Normalizes Status_City_Procession/GameEffect_Status_* & Settlement Admin Diff Echoes Exact Status Name", () =>
        {
            // Exact Match 6 Turn 65-66 Empire 1 (Umayyad) Tik'al scenario:
            // Model guessed Status_City_Procession while the engine status is Status_Settlement_Procession
            // (and Stability Breakdown prints GameEffect_Status_Settlement_Procession).
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 66;
            v.Meta.EmpireIndex = 1;
            v.Settlements[0].SettlementGuid = 1314;
            v.Settlements[0].Name = "Tik'al";
            v.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_Settlement_Procession", InitialDuration = 5, RemainingTurns = 4 },
                new() { DefinitionName = "Status_Settlement_CustomFestival", InitialDuration = 5, RemainingTurns = 5 }
            };

            // (a) Status_City_Procession normalizes cleanly to Status_Settlement_Procession (with OR without active status on city)
            var (reqProc, errProc, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "status", ["definitionName"] = "Status_City_Procession" },
                v);
            var emptyView = BuildBaseEra1View();
            var (reqProcEmpty, errProcEmpty, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "status", ["definitionName"] = "Status_City_Procession" },
                emptyView);
            Assert(reqProc != null && errProc == null && reqProc.DefinitionName == "Status_Settlement_Procession" &&
                   reqProcEmpty != null && errProcEmpty == null && reqProcEmpty.DefinitionName == "Status_Settlement_Procession",
                $"FB#18(a): Status_City_Procession must normalize to Status_Settlement_Procession. Got active={reqProc?.DefinitionName}, empty={reqProcEmpty?.DefinitionName}");

            // (b) Breakdown GameEffect_Status_Settlement_Procession, reverse Status_Settlement_Defiant, and dynamic own-city Status_City_CustomFestival normalize cleanly
            var (reqFx, _, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "status", ["definitionName"] = "GameEffect_Status_Settlement_Procession" },
                v);
            var (reqDefiant, _, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "status", ["definitionName"] = "Status_Settlement_Defiant" },
                v);
            var (reqDyn, _, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "status", ["definitionName"] = "Status_City_CustomFestival" },
                v);
            Assert(reqFx?.DefinitionName == "Status_Settlement_Procession" &&
                   reqDefiant?.DefinitionName == "Status_City_Defiant" &&
                   reqDyn?.DefinitionName == "Status_Settlement_CustomFestival",
                $"FB#18(b): GameEffect_, reverse Status_Settlement_Defiant, and live own-city status swap must normalize cleanly. Got fx={reqFx?.DefinitionName}, def={reqDefiant?.DefinitionName}, dyn={reqDyn?.DefinitionName}");

            // (c) FormatFailure(DefinitionNotFound, status) surfaces own settlement's matching active status DefinitionNames
            var (fCode, fText) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false,
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                DefinitionType = "status",
                DefinitionName = "Status_Bogus_Procession"
            }, v);
            Assert(fCode == "DefinitionNotFound" &&
                   fText.Contains("Status_Settlement_Procession", StringComparison.Ordinal) &&
                   fText.Contains("Active status DefinitionNames on your own settlements", StringComparison.Ordinal),
                $"FB#18(c): status DefinitionNotFound hint must echo viewer's own matching active statuses. Got:\n{fText}");

            // (d) A delayed status must never be labelled applied, even if the expense matches.
            var beforeProc = BuildBaseEra1View();
            beforeProc.Settlements[0].SettlementGuid = 1314;
            beforeProc.Settlements[0].Name = "Tik'al";
            beforeProc.Settlements[0].ProcessionAction=new(){StatusDefinitionName="Status_Settlement_Procession",IsAvailable=true};
            beforeProc.Economy.MoneyStock = 485.4f;
            var afterProc = BuildBaseEra1View();
            afterProc.Settlements[0].SettlementGuid = 1314;
            afterProc.Settlements[0].Name = "Tik'al";
            afterProc.Economy.MoneyStock = 415.4f;
            afterProc.Settlements[0].Yields.Faith = 55f;
            var (okProc, procMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "proc_fb18", ActionType = "settlement_procession", Parameters = new() { ["settlementGuid"] = "1314" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeProc, afterProc);
            Assert(okProc && !procMsg.Contains("AppliedStatus=") && procMsg.Contains("PENDING") &&
                procMsg.Contains("Status_Settlement_Procession",StringComparison.Ordinal),
                $"FB#18(d): settlement_procession diff must wait for the observed effect when ActiveStatuses lags. Got:\n{procMsg}");
        });

        Run("309. V069 Patrol #159 (FB#19): Reconcile HUD TerritoryCount (Main + Attached) With inspect_definition 'number of attached Territories'", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 71;
            v.Meta.EmpireIndex = 1;

            // (a) inspect_definition result containing native "number of attached Territories" appends factual Engine Terminology Note
            var dtoWithTerr = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "civic",
                DefinitionName = "Civics_Economy02",
                ChoiceName = "Civics_Economy02_Choice01",
                LocalizedName = "Land Rights",
                Source = DefinitionInspectionCodes.SourceEngine,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new()
                    {
                        Context = "Definition",
                        EngineSource = "GetSimulationEventEffectsEvaluation",
                        SimpleEffectLines = new List<string> { "Modifies the Economic axis towards Collectivism" },
                        EffectLines = new List<string> { "+10 Food per number of attached Territories on all Cities" }
                    }
                }
            };
            string rendered = DefinitionInspectFormatter.FormatResult(dtoWithTerr, v);
            Assert(rendered.Contains("+10 Food per number of attached Territories on all Cities", StringComparison.Ordinal) &&
                   rendered.Contains("Engine Terminology Note", StringComparison.Ordinal) &&
                   rendered.Contains("Main Territory + Attached Outposts", StringComparison.Ordinal) &&
                   rendered.Contains("minimum `1` per City", StringComparison.Ordinal),
                $"FB#19(a): inspect_definition must clarify Settlement.TerritoryCount = Main + Attached (min 1). Got:\n{rendered}");

            // Unrelated definition without that phrase does NOT emit the TerritoryCount note
            var dtoOther = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "civic",
                DefinitionName = "Civics_Religion04",
                ChoiceName = "Civics_Religion04_Choice02",
                Source = DefinitionInspectionCodes.SourceEngine,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new() { Context = "Definition", EffectLines = new List<string> { "+1 Stability per non-State Religion Follower" } }
                }
            };
            Assert(!DefinitionInspectFormatter.FormatResult(dtoOther, v).Contains("Engine Terminology Note", StringComparison.Ordinal),
                "FB#19(a2): Unrelated inspect_definition must not emit TerritoryCount terminology note.");

            // (b) OfficialEnglishLocalization (EffectHumanizer) reconciles HUD wording while preserving exact 'City TerritoryCount (Main + Attached)' substring
            string hum = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Economy02_Choice01", 400) ?? string.Empty;
            Assert(hum.Contains("City TerritoryCount (Main + Attached)", StringComparison.Ordinal) &&
                   hum.Contains("min 1 per City", StringComparison.Ordinal) &&
                   hum.Contains("number of attached Territories", StringComparison.Ordinal),
                $"FB#19(b): EffectHumanizer TerritoryCount must reconcile min 1 + engine wording. Got: {hum}");
        });

        Run("310. V069 Patrol #159 (FB#20 & FB#22): Wartime Demands Frozen (WrongDiplomaticAction) Across [L2.1], [L2.9], Diplomacy Panel, Notifications & Validator", () =>
        {
            // Exact Match 6 Turn 71/73 E1 (Umayyad) AT WAR with E2 (Mauryans), holding 2 prior incoming demands
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 71;
            v.Meta.EmpireIndex = 1;
            v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherEmpireName = "Mauryans",
                    OtherFactionName = "Civilization_Era2_MauryanEmpire",
                    DiplomaticState = "War",
                    IsAtWar = true,
                    MyWarSupport = 90f,
                    TheirWarSupport = 100f,
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "AcceptDemands", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" },
                        new() { Action = "RefuseDemands", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" },
                        new() { Action = "WithdrawDemands", IsAvailable = false, CanAfford = true, FailureFlags = "OwnerHasNoDemand, WrongDiplomaticAction" },
                        new() { Action = "StallForTime", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus, WrongDiplomaticAction" }
                    }
                }
            };
            v.Diplomacy.Demands = new List<DemandDto>
            {
                new() { Index = 2, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "RefusedMyAgreement", Status = "Invalid", TargetGainType = "DiplomaticAction", TargetGainParamName = "ForceSignMilitaryAgreement", WarScoreCost = 10f, TurnCreated = 66 },
                new() { Index = 3, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "UnprovokedAttack", Status = "Valid", TargetGainType = "Money", MoneyValue = 600f, WarScoreCost = 10f, TurnCreated = 66 }
            };
            v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    Turn = 71, IsNewThisTurn = true, DataType = "DemandsReceivedNotificationData",
                    Category = "DemandsReceived", Fields = new Dictionary<string, string> { ["OtherEmpireIndex"] = "2" }
                }
            };

            // (a) [L2.1] multi-turn deferrable notices omit wartime demands completely
            var defer = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(v);
            Assert(!defer.Any(n => n.Contains("AcceptDemands", StringComparison.Ordinal) || n.Contains("RefuseDemands", StringComparison.Ordinal)),
                $"FB#20(a): [L2.1] must NEVER instruct AcceptDemands/RefuseDemands while AT WAR. Got: {string.Join(" | ", defer)}");

            // (b) [L2.9], diplomacy panel, and DemandsReceived notification all show FROZEN AT WAR and never instruct peacetime Accept/Refuse
            var (prompt, _) = TurnPromptAssembler.Assemble(v, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(prompt.Contains("FROZEN AT WAR (`WrongDiplomaticAction`)", StringComparison.Ordinal) &&
                   prompt.Contains("Status=`FrozenAtWar`", StringComparison.Ordinal) &&
                   !prompt.Contains("action=\"AcceptDemands\" | \"RefuseDemands\"", StringComparison.Ordinal) &&
                   !prompt.Contains("Bilateral Crisis Bundle", StringComparison.Ordinal) &&
                   dipPanel.Contains("FROZEN AT WAR (`WrongDiplomaticAction`)", StringComparison.Ordinal) &&
                   dipPanel.Contains("UNAVAILABLE while AT WAR", StringComparison.Ordinal) &&
                   !dipPanel.Contains("`AcceptDemands` concedes these terms immediately", StringComparison.Ordinal),
                $"FB#20(b): [L2.9]/diplomacy panel/notifications must mark wartime demands FrozenAtWar without peacetime response instructions.\nDipPanel:\n{dipPanel}");

            // (c) Validator explains wartime unavailability clearly on RefuseDemands / AcceptDemands / StallForTime
            foreach (string act in new[] { "RefuseDemands", "AcceptDemands", "StallForTime" })
            {
                string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
                {
                    ActionId = $"war_{act}", ActionType = "diplomatic_action",
                    Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = act }
                }, v);
                Assert(err != null &&
                       err.Contains("UNAVAILABLE while AT WAR", StringComparison.Ordinal) &&
                       err.Contains("WrongDiplomaticAction", StringComparison.Ordinal) &&
                       err.Contains("surrender_terms", StringComparison.Ordinal),
                    $"FB#20(c): {act} during war must explain wartime demand freeze. Got: {err}");
            }
        });

        Run("311. V069 Patrol #159 (HIGH FB#21): claim_wonder Diff Echoes Influence Spent & Dynamic Palette Announces Mid-Turn Unmounted enact_civic With Exact Reason", () =>
        {
            // Exact Match 6 Turn 72 Empire 1 (Umayyad) sequence:
            // Starts with 1149 Inf vs 316 Inf civic cost (enact_civic mounted) -> claim_wonder Forbidden City spends 1050 Inf -> 99 Inf left (< 316 -> enact_civic unmounted!)
            EmpireCompleteHumanView MakeT72View(float infStock, bool wonderClaimed)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 72;
                v.Meta.EmpireIndex = 1;
                v.Economy.InfluenceStock = infStock;
                v.CultureAndCivics.EnactCivicInfluenceCost = 316f;
                v.CultureAndCivics.CanAffordEnactCivic = infStock >= 316f;
                v.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    new() { DefinitionName = "Civics_Economy02", LocalizedName = "Land Rights", Status = "Available", CanEnactNow = true },
                    new() { DefinitionName = "Civics_Society02", LocalizedName = "Colonization", Status = "Available", CanEnactNow = true }
                };
                v.WondersAndProjects.WonderClaimInfluenceThreshold = wonderClaimed ? 1820f : 1050f;
                v.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_ArtificialWonder_Era3_ForbiddenCity",
                        LocalizedName = "Forbidden City",
                        Status = wonderClaimed ? "Claimed" : "Unclaimed",
                        ClaimedByEmpireIndex = wonderClaimed ? 1 : -1,
                        CanClaimNow = !wonderClaimed && infStock >= 1050f
                    }
                };
                return v;
            }

            var before = MakeT72View(1149f, wonderClaimed: false);
            var after = MakeT72View(99f, wonderClaimed: true);

            // (a) claim_wonder diff echoes exact Influence spent, remaining stock, and next threshold
            var (okW, wMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "w_fb21", ActionType = "claim_wonder", Parameters = new() { ["wonderName"] = "Extension_ArtificialWonder_Era3_ForbiddenCity" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                before, after);
            Assert(okW &&
                   wMsg.Contains("Net Influence change=`-1050` (`1149.0 -> 99.0`)", StringComparison.Ordinal) &&
                   wMsg.Contains("NextWonderClaimThreshold=`1820` Inf", StringComparison.Ordinal),
                $"FB#21(a): claim_wonder diff must report net Influence change and remaining stock. Got:\n{wMsg}");

            // (b) Dynamic palette mounts enact_civic before spend and unmounts it with InsufficientInfluence(99<316) after spend
            var prevPal = TurnToolCatalog.EvaluateDynamicPalette(before, new HashSet<string>());
            var nextPal = TurnToolCatalog.EvaluateDynamicPalette(after, new HashSet<string>());
            bool hasReason = nextPal.ExcludedToolsWithReason.TryGetValue("enact_civic", out string? rsn);
            Assert(prevPal.ActiveToolNames.Contains("enact_civic") &&
                   !nextPal.ActiveToolNames.Contains("enact_civic") &&
                   hasReason &&
                   rsn != null &&
                   rsn.Contains("InsufficientInfluence(99<316)", StringComparison.Ordinal),
                $"FB#21(b): enact_civic must unmount when Influence drops 1149 -> 99 (<316). Excluded={nextPal.ExcludedToolsWithReason.GetValueOrDefault("enact_civic")}");

            // (c) FormatNewlyMountedToolsNotice explicitly informs the model WHY enact_civic unmounted mid-turn
            string? notice = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(prevPal, nextPal, after);
            Assert(notice != null &&
                   notice.Contains("Unmounted Action Tool(s) After Mid-Turn State Change", StringComparison.Ordinal) &&
                   notice.Contains("`enact_civic` (`InsufficientInfluence(99<316)`)", StringComparison.Ordinal),
                $"FB#21(c): Palette update notice must announce unmounted enact_civic with exact InsufficientInfluence reason. Got:\n{notice}");

            // Current builds carry affordability independently of stock and price.
            after.Meta.BridgeVersion="0.6.17";
            after.CultureAndCivics.Civics[0].Choices.Add(new(){ChoiceIndex=7,Name="Current"});
            after.CultureAndCivics.EnactCivicInfluenceCostExact=316.001m;
            after.CultureAndCivics.EnactCivicInfluenceCost=316.001f;
            after.CultureAndCivics.CanAffordEnactCivic=null;
            Assert(TurnToolCatalog.EvaluateDynamicPalette(after,new HashSet<string>()).ActiveToolNames.Contains("enact_civic"),
                "Missing affordability cannot veto a listed choice.");
            after.CultureAndCivics.CanAffordEnactCivic=false;
            Assert(TurnToolCatalog.EvaluateDynamicPalette(after,new HashSet<string>()).ExcludedToolsWithReason
                .GetValueOrDefault("enact_civic")=="InsufficientInfluence(99<316.001)",
                "Explicit denial must preserve the current price and balance.");
        });

        Run("312. Match 6 Patrol #23 (FB#23): FoW-Safe Foreign Settlement cityId in map_atlas/map_city/map_hex + battle_preview Coord/Name/District Parity", () =>
        {
            const int w = 76;
            int mainPlazaTile = 33 * w + 20;   // (20,33) Pāṭaliputra Main Plaza
            int adjLandTile = 33 * w + 21;     // (21,33) adjacent open land hex
            int garrisonTile = 34 * w + 20;    // (20,34) E2 Garrison + Spearmen 1871
            int deepWaterTile = 34 * w + 19;   // (19,34) E1 Cog 2392 DeepWater
            int hiddenTile = 10 * w + 10;      // (10,10) Terr#42 unexplored center

            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 74;
            view.Meta.WorldWidth = w;
            view.Meta.WorldHeight = 43;
            view.Meta.WorldWrap = true;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                DiplomaticState = "War",
                IsAtWar = true
            });

            view.Military.OwnArmies.Clear();
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 21, Row = 33, TileIndex = adjLandTile,
                TerritoryIndex = 29, IsOnWater = false, MovementSpeed = 4f, CombatStrength = 81f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1745UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2392UL, OwnerEmpireIndex = 1, Column = 19, Row = 34, TileIndex = deepWaterTile,
                TerritoryIndex = 29, IsOnWater = true, Domain = "Water", MovementSpeed = 4f, CombatStrength = 43f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2393UL, MovementRatio = 0f, HealthRatio = 1f } }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1871UL, OwnerEmpireIndex = 2, Column = 20, Row = 34, TileIndex = garrisonTile,
                TerritoryIndex = 29, IsOnWater = false, CombatStrength = 19f, IsAtWarWithViewer = true
            });

            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 29, Name = "Ebla", OwnerEmpireIndex = 2,
                SettlementGuid = 2155UL, SettlementName = "Pāṭaliputra", SettlementStatus = "City",
                IsOwnedByCity = true, Claimed = true, ExploredRatio = 1.0f, TotalTileCount = 70,
                AdminCenterTileIndex = mainPlazaTile, NumberOfDistricts = 33, DominantCultureEmpireIndex = 2
            });
            // Synthetic FoW-guard test: foreign territory whose center is NOT explored (SettlementName="" & AdminCenterTileIndex=-1)
            // plus an unexplored cloud territory (ExploredRatio=0) — NEITHER may ever leak SettlementGuid!
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 42, Name = "HiddenEdge", OwnerEmpireIndex = 3,
                SettlementGuid = 9999UL, SettlementName = "", SettlementStatus = "City",
                IsOwnedByCity = true, Claimed = true, ExploredRatio = 0.05f, TotalTileCount = 57,
                AdminCenterTileIndex = -1, DominantCultureEmpireIndex = 3
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 43, Name = "UnexploredCloud", OwnerEmpireIndex = 3,
                SettlementGuid = 8888UL, SettlementName = "SecretCapital", SettlementStatus = "City",
                IsOwnedByCity = true, Claimed = true, ExploredRatio = 0f, TotalTileCount = 50,
                AdminCenterTileIndex = hiddenTile, DominantCultureEmpireIndex = 3
            });

            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = mainPlazaTile, Column = 20, Row = 33, TerritoryIndex = 29, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 5, DistrictName = "Extension_Base_CityCenter", MovementType = "Ground", MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = adjLandTile, Column = 21, Row = 33, TerritoryIndex = 29, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", Elevation = 6, MovementType = "Ground", MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = garrisonTile, Column = 20, Row = 34, TerritoryIndex = 29, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", Elevation = 5, DistrictName = "Extension_Base_Military", VisibleArmyGuid = 1871UL, MovementType = "Ground", MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = deepWaterTile, Column = 19, Row = 34, TerritoryIndex = 29, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Ocean", Elevation = 2, IsWater = true, MovementType = "DeepWater", MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = hiddenTile, Column = 10, Row = 10, TerritoryIndex = 42, VisibilityState = "ExploredFogged", TerrainType = "TerrainType_Prairie", Elevation = 4, MovementType = "Ground", MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable" }
            };

            // (a) map_atlas, map_city (by terrId AND by foreign city name), and map_hex expose cityId=2155 for explored Pāṭaliputra
            string atlas = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
            Assert(atlas.Contains("City=Pāṭaliputra, cityId=2155", StringComparison.Ordinal),
                $"FB#23(a): map_atlas must expose explored foreign cityId=2155. Got:\n{atlas}");
            string mapCityByTerr = LiveMapDatabase.ExecuteMapCity(view, "29", null);
            Assert(mapCityByTerr.Contains("cityId=2155", StringComparison.Ordinal) &&
                   mapCityByTerr.Contains("Combat Target Reference", StringComparison.Ordinal) &&
                   mapCityByTerr.Contains("targetX=<x>, targetY=<y>", StringComparison.Ordinal),
                $"FB#23(a): map_city(29) must expose foreign cityId=2155 and coordinate/GUID target guidance. Got:\n{mapCityByTerr}");
            string mapCityByName = LiveMapDatabase.ExecuteMapCity(view, "Pāṭaliputra", null);
            Assert(mapCityByName.Contains("Terr#29", StringComparison.Ordinal) &&
                   mapCityByName.Contains("cityId=2155", StringComparison.Ordinal),
                $"FB#23(a): map_city('Pāṭaliputra') must resolve explored foreign city by SettlementName. Got:\n{mapCityByName}");
            string mapHex = LiveMapDatabase.ExecuteMapHex(view, 20, 33, null, null, 1);
            Assert(mapHex.Contains("Owner=E2(City,cityId=2155,CultureDom=E2)", StringComparison.Ordinal),
                $"FB#23(a): map_hex must expose explored foreign cityId=2155 on Terr#29 hexes. Got:\n{mapHex}");

            // (b) Strict FoW Anti-Cheat: unseen-center Terr#42 and unexplored-cloud Terr#43 NEVER leak GUIDs or names
            Assert(!atlas.Contains("9999", StringComparison.Ordinal) &&
                   !atlas.Contains("8888", StringComparison.Ordinal),
                $"FB#23(b) FoW violation: unseen foreign settlements must NEVER leak GUIDs in map_atlas. Got:\n{atlas}");
            string hiddenHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, 1);
            Assert(!hiddenHex.Contains("9999", StringComparison.Ordinal),
                $"FB#23(b) FoW violation: unseen-center Terr#42 must NEVER leak cityId=9999 in map_hex. Got:\n{hiddenHex}");
            var secretByName = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                new Dictionary<string, string> { ["targetCityId"] = "SecretCapital" }, view, 1744UL);
            Assert(secretByName.Request == null && secretByName.ErrorCode == "InvalidTarget",
                "FB#23(b) FoW violation: unexplored cloud city name must never resolve to a GUID in battle_preview.");

            // (c) battle_preview targetX+targetY, targetCityId="20,33", targetCityId="Pataliputra", and invalid targetCityId
            var byCoords = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                new Dictionary<string, string> { ["targetX"] = "20", ["targetY"] = "33" }, view, 1744UL);
            Assert(byCoords.Request != null && byCoords.Request.TargetTileIndex == mainPlazaTile && byCoords.Request.TargetGuid == 0UL,
                "FB#23(c): targetX=20, targetY=33 must resolve directly to TargetTileIndex=2528 without needing a settlement GUID.");
            var coordPreflight = InspectionAndMetaToolHandler.TryPreflightBattlePreview(view, view.Military.OwnArmies[0], byCoords.Request!);
            Assert(!coordPreflight.IsBlocked,
                $"FB#23(c): adjacent LiveVisible hostile City Main Plaza via targetX/targetY must pass preflight. Got: {coordPreflight.Message}");

            var byCoordInCityId = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                new Dictionary<string, string> { ["targetCityId"] = "20,33" }, view, 1744UL);
            Assert(byCoordInCityId.Request==null && byCoordInCityId.ErrorCode=="InvalidTarget","Coordinates became an ID.");
            view.Map.HexTilesIncluded=true;
            view.Map.ExploredHexTiles.Single(h=>h.TileIndex==mainPlazaTile).VisibilityState="ExploredFogged";
            var hiddenPreview=InspectionAndMetaToolHandler.TryPreflightBattlePreview(view,view.Military.OwnArmies[0],byCoords.Request!);
            Assert(hiddenPreview.IsBlocked && hiddenPreview.UnavailableReason=="NotVisible","Fogged preview.");
            foreach (string raw in new[]{"Pataliputra","not_a_city","(20,33)","0","-1","+2155"})
            {
                var invalid=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(new(){{"targetCityId",raw}},view,1744);
                Assert(invalid.Request==null && invalid.ErrorCode=="InvalidTarget","A name, coordinate or signed ID was coerced.");
            }
            var exact=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(new(){{"targetCityId","2155"}},view,1744);
            Assert(exact.Request?.TargetSettlementGuid==2155 && exact.Request.TargetGuid==0,
                "City and district aliases must be distinct.");
            var spec=TurnToolCatalog.AllSpecs["battle_preview"];
            foreach (var k in new[]{"targetX","targetY","targetArmyId","targetCityId","targetDistrictId","maxTurns"})
                Assert(spec.ParameterNames.Contains(k),$"Missing explicit selector {k}.");
        });

        Run("313. Match 6 Patrol #24 (HIGH FB#24): Simultaneous Battle Confirmation -> BattleClosed Post-Battle Outcome Summary & Concurrent-Race Notice", () =>
        {
            var before = BuildBaseEra1View();
            before.Meta.EmpireIndex = 1;
            before.Meta.Turn = 77;
            before.Meta.NumberOfMajorEmpires = 6;
            before.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherFactionName = "Civilization_Era3_AztecEmpire",
                DiplomaticState = "War",
                IsAtWar = true
            });
            before.Military.OwnArmies.Clear();
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 21, Row = 34, TileIndex = 34 * 76 + 21,
                CombatStrength = 81f, HealthRatio = 1f, IsLocked = true, ViewerBattleSlot = 0,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 1UL, HealthRatio = 1f },
                    new() { UnitGuid = 2UL, HealthRatio = 1f }
                }
            });
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2392UL, OwnerEmpireIndex = 1, Column = 22, Row = 40, TileIndex = 40 * 76 + 22,
                CombatStrength = 43f, HealthRatio = 0.9f, IsLocked = false, ViewerBattleSlot = -1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 3UL, HealthRatio = 0.9f } }
            });
            before.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    ViewerBattleSlot = 0, BattleGuid = 2688UL, BattleState = "Confirmation", IsFinished = false,
                    AttackerEmpireIndex = 2, DefenderEmpireIndex = 1,
                    AttackerMainArmyGuid = 2208UL, DefenderMainArmyGuid = 1744UL, DefenderConfirmationReady=false,
                    ViewerTurn = new(){EmpireIndex=1,BattleState="Confirmation",ViewerRole="Defender",
                        OwnContenderVerified=true,ForceAIControl=false,CanConfirmNow=true,CanSetAiControlNow=false},
                    CanHumanInstantResolve = true
                }
            };

            // (a) Engaged own army 1744 destroyed concurrently by E2 instant-resolve -> BattleClosed summarizes loss + live roster
            var afterLost = BuildBaseEra1View();
            afterLost.Meta.EmpireIndex = 1;
            afterLost.Meta.Turn = 77;
            afterLost.Diplomacy.MajorRelations = before.Diplomacy.MajorRelations;
            afterLost.Military.OwnArmies = new List<ArmyCompleteState> { before.Military.OwnArmies[1] };
            afterLost.Military.ActiveBattles = new List<BattleCompleteState>();

            string closedLost = SimulationOrderToolHandler.FormatBattleClosedMessage(before, afterLost, 2688UL);
            Assert(closedLost.Contains("ERROR [BattleClosed]", StringComparison.Ordinal) &&
                   closedLost.Contains("battleId=2688", StringComparison.Ordinal) &&
                   closedLost.Contains("NOT a broken tool", StringComparison.Ordinal) &&
                   closedLost.Contains("Army `1744` DESTROYED", StringComparison.Ordinal) &&
                   closedLost.Contains("OwnArmies=1", StringComparison.Ordinal) &&
                   closedLost.Contains("RemainingActiveBattles=0", StringComparison.Ordinal),
                $"FB#24(a): BattleClosed must summarize destroyed army 1744 and live roster. Got:\n{closedLost}");

            // (b) Engaged own army 1744 retreated/survived -> BattleClosed reports moved/retreated coords, HP, and unlocked status
            var afterRetreated = BuildBaseEra1View();
            afterRetreated.Meta.EmpireIndex = 1;
            afterRetreated.Meta.Turn = 77;
            afterRetreated.Diplomacy.MajorRelations = before.Diplomacy.MajorRelations;
            afterRetreated.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 22, Row = 35, TileIndex = 35 * 76 + 22,
                    CombatStrength = 52f, HealthRatio = 0.55f, IsLocked = false, ViewerBattleSlot = -1,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, HealthRatio = 0.55f } }
                },
                before.Military.OwnArmies[1]
            };
            afterRetreated.Military.ActiveBattles = new List<BattleCompleteState>();

            string closedSurvived = SimulationOrderToolHandler.FormatBattleClosedMessage(before, afterRetreated, 2688UL);
            Assert(closedSurvived.Contains("Army `1744` SURVIVED moved/retreated (21,34)->(22,35)", StringComparison.Ordinal) &&
                   closedSurvived.Contains("HP=`55%`", StringComparison.Ordinal) &&
                   closedSurvived.Contains("Locked=`False`", StringComparison.Ordinal),
                $"FB#24(b): BattleClosed must report surviving/retreated army coords, HP, and unlocked state. Got:\n{closedSurvived}");

            // (c) A six-player game can include E5. The same notice does not apply to a minor.
            var seedView = BuildBaseEra1View();
            seedView.Meta.EmpireIndex = 1;
            seedView.Military.ActiveBattles = new List<BattleCompleteState>();
            var ctx = new ToolSessionContext(77, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(seedView);
            var active = before.Military.ActiveBattles.Single();
            active.AttackerEmpireIndex = 5;
            active.DefenderConfirmationReady = null;
            string unknown = ctx.BuildSimultaneousMidTurnAlertIfChanged(before);
            Assert(!unknown.Contains("ACTIVE BATTLE ALERT"),"Unknown readiness woke a player.");
            active.DefenderConfirmationReady = false;
            string majorAlert = ctx.BuildSimultaneousMidTurnAlertIfChanged(before);
            Assert(majorAlert.Contains("[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]", StringComparison.Ordinal) &&
                   majorAlert.Contains("Simultaneous-Turn Notice.", StringComparison.Ordinal) &&
                   majorAlert.Contains("BattleClosed", StringComparison.Ordinal) &&
                   !majorAlert.Contains("instant-resolve or retreat", StringComparison.Ordinal),
                $"FB#24(c): Major-vs-Major mid-turn Confirmation alert must include factual simultaneous-turn race notice. Got:\n{majorAlert}");

            var minorBattleView = BuildBaseEra1View();
            minorBattleView.Meta.EmpireIndex = 1;
            minorBattleView.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    ViewerBattleSlot = 1, BattleGuid = 2699UL, BattleState = "Confirmation", IsFinished = false,
                    AttackerEmpireIndex = 70, DefenderEmpireIndex = 1, CanHumanInstantResolve = true,
                    DefenderConfirmationReady=false, ViewerTurn = new(){EmpireIndex=1,BattleState="Confirmation",
                        ViewerRole="Defender",OwnContenderVerified=true,ForceAIControl=false,CanConfirmNow=true,CanSetAiControlNow=false}
                }
            };
            string minorAlert = ctx.BuildSimultaneousMidTurnAlertIfChanged(minorBattleView);
            Assert(minorAlert.Contains("battleId=\"2699\"", StringComparison.Ordinal) &&
                   !minorAlert.Contains("Simultaneous-Turn Notice.", StringComparison.Ordinal),
                $"FB#24(c): Wildlife/Minor Confirmation alert must NOT emit Major-Empire concurrent-race notice. Got:\n{minorAlert}");
        });

        Run("314. Match 6 Patrol #24 (FB#25): view_panel(cultures) targetId='stars'|'options' Filters & Era Stars Survive 900-Char Continuation Compaction", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 79;
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.CurrentFactionName = "Civilization_Era3_UmayyadCaliphate";
            view.EraAndCulture.CurrentFactionLocalizedName = "Umayyads";
            view.EraAndCulture.AffinityOrientation = "Scientist";
            view.EraAndCulture.EraStarsEarned = 5;
            view.EraAndCulture.EraStarsRequired = 7;
            view.EraAndCulture.IsNextEraUnlocked = false;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Era3_Agrarian", LocalizedName = "Agrarian Star", Orientation = "Agrarian", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 29, NextThreshold = 40, FameReward = 100 },
                new() { DefinitionName = "Fame_EraStar_Era3_Builder", LocalizedName = "Builder Star", Orientation = "Builder", UnlockedLevel = 2, MaxLevel = 3, CurrentScore = 43, NextThreshold = 60, FameReward = 300 },
                new() { DefinitionName = "Fame_EraStar_Era3_Merchant", LocalizedName = "Merchant Star", Orientation = "Merchant", UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 5800, NextThreshold = 12000, FameReward = 200 },
                new() { DefinitionName = "Fame_EraStar_Era3_Scientist", LocalizedName = "Scientist Star", Orientation = "Scientist", UnlockedLevel = 2, MaxLevel = 3, CurrentScore = 30, NextThreshold = 33, FameReward = 450 },
                new() { DefinitionName = "Fame_EraStar_Era3_Aesthete", LocalizedName = "Aesthete Star", Orientation = "Aesthete", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 4200, NextThreshold = 8000, FameReward = 100 },
                new() { DefinitionName = "Fame_EraStar_Era3_Militarist", LocalizedName = "Militarist Star", Orientation = "Militarist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 12, NextThreshold = 20, FameReward = 100 },
                new() { DefinitionName = "Fame_EraStar_Era3_Expansionist", LocalizedName = "Expansionist Star", Orientation = "Expansionist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 6, NextThreshold = 9, FameReward = 100 }
            };
            view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Civilization_Era4_DutchRepublic", LocalizedName = "Dutch", Orientation = "Merchant", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_EdoJapan", LocalizedName = "Edo Japanese", Orientation = "Aesthete", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_Haudenosaunee", LocalizedName = "Haudenosaunee", Orientation = "Agrarian", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_Joseon", LocalizedName = "Joseon", Orientation = "Scientist", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_MingChina", LocalizedName = "Ming", Orientation = "Aesthete", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_MughalEmpire", LocalizedName = "Mughals", Orientation = "Builder", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_OttomanEmpire", LocalizedName = "Ottomans", Orientation = "Expansionist", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_Poles", LocalizedName = "Poles", Orientation = "Militarist", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_Spain", LocalizedName = "Spanish", Orientation = "Expansionist", IsAvailable = true, Status = "Available" },
                new() { FactionName = "Civilization_Era4_Venice", LocalizedName = "Venetians", Orientation = "Merchant", IsAvailable = true, Status = "Available" }
            };

            // (a) targetId="stars" returns compact Era Stars only (all 7 scores/thresholds/Fame, NO Next-Era gallery)
            string starsPanel = EnginePanelInspector.InspectPanel(view, "cultures", "stars");
            Assert(starsPanel.Length < 2200 &&
                   starsPanel.Contains("[Filter=stars]", StringComparison.Ordinal) &&
                   starsPanel.Contains("Scientist* 2/3(30/33,+450F)", StringComparison.Ordinal) &&
                   starsPanel.Contains("Score `30 / 33`", StringComparison.Ordinal) &&
                   starsPanel.Contains("Next Reward `+450` Fame", StringComparison.Ordinal) &&
                   starsPanel.Contains("Expansionist 0/3(6/9,+100F)", StringComparison.Ordinal) &&
                   !starsPanel.Contains("### Next-Era Culture Options", StringComparison.Ordinal),
                $"FB#25(a): view_panel(cultures, targetId='stars') must return compact Era Stars without the evolution gallery. Len={starsPanel.Length}\n{starsPanel}");

            // (b) targetId="options" returns Next-Era Culture Options gallery without Era Star Progress
            string optionsPanel = EnginePanelInspector.InspectPanel(view, "cultures", "options");
            Assert(optionsPanel.Contains("[Filter=options]", StringComparison.Ordinal) &&
                   optionsPanel.Contains("### Next-Era Culture Options", StringComparison.Ordinal) &&
                   optionsPanel.Contains("Civilization_Era4_Joseon", StringComparison.Ordinal) &&
                   !optionsPanel.Contains("### Era Star Progress", StringComparison.Ordinal),
                $"FB#25(b): view_panel(cultures, targetId='options') must return the Next-Era Culture gallery only. Got:\n{optionsPanel}");

            // (c) Full view_panel(cultures) puts Era Star Snapshot + Era Star Progress BEFORE Rule wall;
            //     even under aggressive 900-char T79 continuation compaction, ALL 7 Era Star scores/thresholds survive!
            string fullCultures = EnginePanelInspector.InspectPanel(view, "cultures", null);
            int idxStars = fullCultures.IndexOf("### Era Star Progress", StringComparison.Ordinal);
            int idxRule = fullCultures.IndexOf("- *Rule*:", StringComparison.Ordinal);
            Assert(idxStars > 0 && idxRule > idxStars,
                $"FB#25(c): ### Era Star Progress must appear BEFORE the long - *Rule*: paragraph (idxStars={idxStars}, idxRule={idxRule}).");

            string compacted900 = ContinuationPromptBudget.BuildToolSummary(fullCultures, 900, "view_panel");
            Assert(compacted900.Contains("Agrarian 0/3(29/40,+100F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Builder 2/3(43/60,+300F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Merchant 1/3(5800/12000,+200F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Scientist* 2/3(30/33,+450F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Aesthete 0/3(4200/8000,+100F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Militarist 0/3(12/20,+100F)", StringComparison.Ordinal) &&
                   compacted900.Contains("Expansionist 0/3(6/9,+100F)", StringComparison.Ordinal),
                $"FB#25(c): All 7 Era Star scores/thresholds/Fame must survive 900-char continuation compaction! Got:\n{compacted900}");

            // (d) view_panel static schema advertises 'stars' | 'options' filter on targetId (4-empire byte-identical)
            Assert(TurnToolCatalog.TryGetSpec("view_panel", out var vpSpec), "view_panel spec must exist.");
            string vpTargetDesc = System.Text.Json.JsonSerializer.SerializeToElement(vpSpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("targetId").GetProperty("description").GetString() ?? string.Empty;
            Assert(vpTargetDesc.Contains("'stars' | 'options'", StringComparison.Ordinal),
                $"FB#25(d): view_panel targetId schema must document 'stars' | 'options' filter. Got: {vpTargetDesc}");
        });

        Run("315. Match 6 Patrol #24 (FB#27): RefuseDemands vs Persistent OtherHasDemand Treaty Lock Clarified Across Diff, Panel, [L2.9], and Validator", () =>
        {
            EmpireCompleteHumanView MakeT81DemandView(bool refused)
            {
                var v = BuildBaseEra1View();
                v.Meta.EmpireIndex = 1;
                v.Meta.Turn = 81;
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherFactionName = "Civilization_Era3_AztecEmpire",
                        DiplomaticState = "Peace",
                        IsAtWar = false,
                        MyWarSupport = 6f,
                        TheirWarSupport = 12f,
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new() { Action = "RefuseDemands", IsAvailable = !refused, CanAfford = !refused, FailureFlags = refused ? "DemandRefused" : "None" },
                            new() { Action = "AcceptDemands", IsAvailable = !refused, CanAfford = !refused, FailureFlags = refused ? "DemandRefused" : "None" },
                            new() { Action = "ProposeCulturalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "OtherHasDemand" }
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
                        GrievanceType = "Trespassing",
                        TargetGainType = "Money",
                        MoneyValue = 900f,
                        Status = "Valid",
                        TurnCreated = 79,
                        WarScoreCost = 10f
                    }
                };
                return v;
            }

            var beforeRefuse = MakeT81DemandView(refused: false);
            var afterRefuse = MakeT81DemandView(refused: true);

            // (a) RefuseDemands diff explicitly explains refusal does NOT clear OtherHasDemand (requires claimant WithdrawDemands or war/peace)
            var (okRef, refMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "ref_fb27", ActionType = "diplomatic_action", Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "RefuseDemands" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeRefuse, afterRefuse);
            Assert(okRef &&
                   refMsg.Contains("OtherHasDemand", StringComparison.Ordinal) &&
                   refMsg.Contains("WithdrawDemands", StringComparison.Ordinal),
                $"FB#27(a): RefuseDemands diff must explain persistent OtherHasDemand treaty lock until WithdrawDemands or war/peace. Got:\n{refMsg}");

            // (b) Both pre-refusal and post-refusal [L2.9] & diplomacy panel clarify that RefuseDemands does NOT clear OtherHasDemand
            var (promptBefore, _) = TurnPromptAssembler.Assemble(beforeRefuse, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(promptBefore.Contains("RefuseDemands` declines without clearing `OtherHasDemand`", StringComparison.Ordinal),
                $"FB#27(b): pre-refusal [L2.9] Treaty Lock must NOT imply RefuseDemands unlocks proposals. Got:\n{promptBefore}");

            var (promptAfter, _) = TurnPromptAssembler.Assemble(afterRefuse, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dipAfter = EnginePanelInspector.InspectPanel(afterRefuse, "diplomacy", "2");
            Assert(promptAfter.Contains("Treaty Lock (`PendingDemand` — Already Refused)", StringComparison.Ordinal) &&
                   promptAfter.Contains("refusal does NOT clear `OtherHasDemand`", StringComparison.Ordinal) &&
                   dipAfter.Contains("STILL locks normal treaty proposals (`OtherHasDemand`)", StringComparison.Ordinal) &&
                   dipAfter.Contains("WithdrawDemands", StringComparison.Ordinal),
                $"FB#27(b): post-refusal [L2.9] & diplomacy panel must clarify persistent OtherHasDemand lock. Dip:\n{dipAfter}");

            // (c) ProposeCulturalAgreement validator explains OtherHasDemand for BOTH already-refused AND unrefused demands with concrete next steps
            var propCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "ProposeCulturalAgreement" }
            };
            string? errAfter = SimulationOrderToolHandler.ValidateAgainstLiveState(propCmd, afterRefuse);
            Assert(errAfter != null &&
                   errAfter.Contains("OtherHasDemand", StringComparison.Ordinal) &&
                   errAfter.Contains("refusal does NOT clear `OtherHasDemand`", StringComparison.Ordinal) &&
                   errAfter.Contains("send_message", StringComparison.Ordinal) &&
                   errAfter.Contains("WithdrawDemands", StringComparison.Ordinal),
                $"FB#27(c): OtherHasDemand error on already-refused demand must explain persistent lock and concrete next steps. Got:\n{errAfter}");

            string? errBefore = SimulationOrderToolHandler.ValidateAgainstLiveState(propCmd, beforeRefuse);
            Assert(errBefore != null &&
                   errBefore.Contains("AcceptDemands", StringComparison.Ordinal) &&
                   errBefore.Contains("without clearing `OtherHasDemand`", StringComparison.Ordinal),
                $"FB#27(c): OtherHasDemand error on unrefused demand must contrast AcceptDemands vs RefuseDemands. Got:\n{errBefore}");
        });

        Run("316. Match 6 Patrol #25 (FB#28): view_panel(cities) Queue-First Ordering, Legend-After-Content, 6-Candidate Cap & targetId Section/Category Filters", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 83;
            var memphis = view.Settlements[0];
            memphis.SettlementGuid = 815UL;
            memphis.Name = "Memphis";
            memphis.Status = "City";
            memphis.IsAbleToProduce = true;
            memphis.Population = 30f;
            memphis.PopulationLimit = 39f;
            memphis.GrowthNet = -3.3f;
            memphis.GrowthStock = 15.2f;
            memphis.GrowthLimit = 100f;
            memphis.FoodProduced = 284.9f;
            memphis.PopulationConsumption = 270f;
            memphis.Yields = new FimsDto { Food = -3.3f, Industry = 120f, Money = 50f, Science = 90f, Influence = 40f, Faith = 20f };
            memphis.StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "District", Gain = -85f },
                new() { Label = "Aqueduct", Gain = 15f }
            };
            memphis.IndustryBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "District", Gain = 64f },
                new() { Label = "Forge", Gain = 14f }
            };
            memphis.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family02_01", LocalizedName = "Manuscript Atelier", ProductionCost = 420f, InvestedProduction = 100f, TurnsRemainingEstimate = 3f, TargetTileIndex = -1 },
                new() { QueueIndex = 1, DefinitionName = "Infrastructure_Industry_Family01_02", LocalizedName = "Charcoal Kiln", ProductionCost = 240f, InvestedProduction = 0f, TurnsRemainingEstimate = 2f, TargetTileIndex = -1 }
            };
            var manyTiles = Enumerable.Range(0, 20).Select(i => new DistrictPlacementOptionDto
            {
                TileIndex = 10 * 76 + 10 + i, Column = 10 + i, Row = 10, TerritoryIndex = memphis.MainTerritoryIndex,
                RawTileFims = new FimsDto { Food = 2f }
            }).ToList();
            memphis.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension", IsAvailable = true, ProductionCost = 180f, BuyoutWithMoneyCost = 540f, ValidPlacementTiles = manyTiles },
                new() { DefinitionName = "Infrastructure_Food_Family01_02", LocalizedName = "Granary", Category = "Infrastructure", IsAvailable = true, ProductionCost = 210f, BuyoutWithMoneyCost = 630f },
                new() { DefinitionName = "Infrastructure_Food_Family04_01", LocalizedName = "Flood Irrigation", Category = "Infrastructure", IsAvailable = false, FailureFlags = "DescriptorNotUseful", ProductionCost = 260f },
                new() { DefinitionName = "LandUnit_Era3_Common_Pikemen", LocalizedName = "Pikemen", Category = "Unit", IsAvailable = true, ProductionCost = 220f, PopulationInstantCost = 1f, BuyoutWithMoneyCost = 660f },
                new() { DefinitionName = "Repeatable_Food", LocalizedName = "Harvest Festival", Category = "Repeatable", IsAvailable = true, ProductionCost = 300f }
            };

            // (a) Full view_panel(cities, "815"): Queue appears BEFORE Breakdowns & Settlement HUD Legend; district preview capped at 6 (not 24)
            string fullCity = EnginePanelInspector.InspectPanel(view, "cities", "815");
            int idxQueue = fullCity.IndexOf("- **Active Construction Queue", StringComparison.Ordinal);
            int idxBreak = fullCity.IndexOf("- **Stability Breakdown", StringComparison.Ordinal);
            int idxLegend = fullCity.IndexOf("Settlement HUD Legend (full human-UI parity", StringComparison.Ordinal);
            Assert(idxQueue > 0 && idxBreak > idxQueue && idxLegend > idxBreak,
                $"FB#28(a): Queue must precede Breakdowns and Legend must sit at bottom (idxQueue={idxQueue}, idxBreak={idxBreak}, idxLegend={idxLegend}).");
            Assert(fullCity.Contains("showing 6 of 20", StringComparison.Ordinal) &&
                   fullCity.Contains("targetId=\"815:catalog\"", StringComparison.Ordinal),
                $"FB#28(a): Full cities panel must cap district hex list at 6 and advertise narrow section filters. Got:\n{fullCity}");

            // (b) targetId="815:catalog" returns queue + full selectable catalog without Legend or FIMS breakdowns
            string catalogOnly = EnginePanelInspector.InspectPanel(view, "cities", "815:catalog");
            Assert(catalogOnly.Contains("[Filter=catalog]", StringComparison.Ordinal) &&
                   catalogOnly.Contains("Infrastructure_Science_Family02_01", StringComparison.Ordinal) &&
                   catalogOnly.Contains("Farmers Quarter", StringComparison.Ordinal) &&
                   catalogOnly.Contains("Infrastructure_Food_Family01_02", StringComparison.Ordinal) &&
                   catalogOnly.Contains("Pikemen", StringComparison.Ordinal) &&
                   catalogOnly.Contains("Repeatable_Food", StringComparison.Ordinal) &&
                   !catalogOnly.Contains("Settlement HUD Legend", StringComparison.Ordinal) &&
                   !catalogOnly.Contains("Stability Breakdown", StringComparison.Ordinal),
                $"FB#28(b): 815:catalog must include queue + all build categories without Legend/Breakdowns. Got:\n{catalogOnly}");

            // (c) targetId="815:infra" & "Memphis:infra" return ONLY queue + Infrastructures (including locked Flood Irrigation)
            string infraOnly = EnginePanelInspector.InspectPanel(view, "cities", "815:infra");
            Assert(infraOnly.Contains("[Filter=infra]", StringComparison.Ordinal) &&
                   infraOnly.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   infraOnly.Contains("Infrastructure_Food_Family01_02", StringComparison.Ordinal) &&
                   infraOnly.Contains("Flood Irrigation", StringComparison.Ordinal) &&
                   !infraOnly.Contains("Extension_Base_Food", StringComparison.Ordinal) &&
                   !infraOnly.Contains("Pikemen", StringComparison.Ordinal) &&
                   !infraOnly.Contains("Settlement HUD Legend", StringComparison.Ordinal),
                $"FB#28(c): 815:infra must isolate Food/City Infrastructures without Districts/Units/Legend. Got:\n{infraOnly}");
            string infraByName = EnginePanelInspector.InspectPanel(view, "cities", "Memphis:infra");
            Assert(infraByName.Contains("Infrastructure_Food_Family01_02", StringComparison.Ordinal) && infraByName.Contains("cityId=815", StringComparison.Ordinal),
                "FB#28(c): city-name filter 'Memphis:infra' must resolve Memphis (815).");

            // (d) queue, districts, units, projects, overview section filters each isolate cleanly
            string queueOnly = EnginePanelInspector.InspectPanel(view, "cities", "815:queue");
            Assert(queueOnly.Contains("Infrastructure_Science_Family02_01", StringComparison.Ordinal) &&
                   queueOnly.Contains("Charcoal Kiln", StringComparison.Ordinal) &&
                   !queueOnly.Contains("Selectable Build Catalog", StringComparison.Ordinal),
                "FB#28(d): 815:queue must show queue rows without build catalog.");
            string unitsOnly = EnginePanelInspector.InspectPanel(view, "cities", "815:units");
            Assert(unitsOnly.Contains("Pikemen", StringComparison.Ordinal) && !unitsOnly.Contains("Infrastructure_Food_Family01_02", StringComparison.Ordinal),
                "FB#28(d): 815:units must isolate Units.");
            string overviewOnly = EnginePanelInspector.InspectPanel(view, "cities", "815:overview");
            Assert(overviewOnly.Contains("Stability Breakdown", StringComparison.Ordinal) &&
                   !overviewOnly.Contains("Selectable Build Catalog", StringComparison.Ordinal),
                "FB#28(d): 815:overview must isolate breakdowns/admin without build catalog.");

            // (e) Compacted cities panel preserves Queue head [0] & points to targetId="<cityId>:catalog" / "<cityId>:infra",
            //     while narrow 815:infra stays small enough to pass through uncompacted + static schema updated
            string compactedCity = ContinuationPromptBudget.BuildToolSummary(fullCity, 1800, "view_panel");
            Assert(compactedCity.Contains("Infrastructure_Science_Family02_01", StringComparison.Ordinal) &&
                   compactedCity.Contains("targetId=\"<cityId>:catalog\"", StringComparison.Ordinal) &&
                   compactedCity.Contains("\"<cityId>:infra\"", StringComparison.Ordinal),
                $"FB#28(e): Compacted cities panel must preserve queue head and point to :catalog/:infra filters. Got:\n{compactedCity}");
            Assert(ContinuationPromptBudget.BuildToolSummary(infraOnly, 2400, "view_panel") == infraOnly,
                $"FB#28(e): Narrow 815:infra ({infraOnly.Length} chars) must survive uncompacted within a normal tool budget.");

            Assert(TurnToolCatalog.TryGetSpec("view_panel", out var vpSpec2), "view_panel spec must exist.");
            string vpTargetDesc2 = System.Text.Json.JsonSerializer.SerializeToElement(vpSpec2.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("targetId").GetProperty("description").GetString() ?? string.Empty;
            Assert(vpTargetDesc2.Contains("cityId:catalog|infra|districts|units|projects|queue|overview", StringComparison.Ordinal),
                $"FB#28(e): view_panel schema targetId must advertise cities section filters. Got: {vpTargetDesc2}");
        });
    }
}
