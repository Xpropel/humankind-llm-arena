using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_200_Plus(Action<string, Action> Run)
    {
        Run("200. Patrol #116 (FB#106-#111): Alliance Non-Auto-War Rule, map_city Typo Suggestion & freeOnly EngineUnfilteredTotal, Resource Alias Normalization, Ocean Unsettleable map_hex & Hidden-Tool Priority, EraStar Threshold Formula", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) FB#106: Alliance Treaty Terms & Manual Ch.04 state exact IL-proven non-auto-war rule
            string ch04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(ch04.Contains("Alliance & Ongoing/Future Wars", StringComparison.Ordinal) &&
                   ch04.Contains("does **NOT** automatically declare war", StringComparison.Ordinal) &&
                   ch04.Contains("NotJoiningWar", StringComparison.Ordinal) &&
                   ch04.Contains("AlliedWithMyEnemy", StringComparison.Ordinal),
                "FB#106 Manual Ch.04 must document IL-verified Alliance war-joining & NotJoiningWar/AlliedWithMyEnemy rules.");
            string allianceTerms = EnginePanelInspector.FormatTreatyTermsSummary("Alliance", 0f, "Proposed", true);
            Assert(allianceTerms.Contains("does NOT auto-join ongoing or future wars", StringComparison.Ordinal),
                $"FB#106 Alliance terms summary must note non-auto-war grievance semantics. Got: {allianceTerms}");

            // (b) FB#107: map_city typo `Extension_Base_Research` keeps CatalogReason=UnknownDefinition AND suggests `Extension_Base_Science`
            var cityView = BuildBaseEra1View();
            cityView.Meta.WorldWidth = 76;
            cityView.Meta.WorldHeight = 46;
            cityView.Settlements[0].SettlementGuid = 818UL;
            cityView.Settlements[0].Name = "Memphis";
            cityView.Settlements[0].MainTerritoryIndex = 40;
            cityView.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Science",
                LocalizedName = "Research Quarter",
                Category = "ExtensionDistrict",
                IsAvailable = true,
                ProductionCost = 388f,
                ValidPlacementTilesTotalCount = 2,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 27 * 76 + 48, Column = 48, Row = 27, TerritoryIndex = 40 },
                    new() { TileIndex = 28 * 76 + 50, Column = 50, Row = 28, TerritoryIndex = 40 }
                }
            });
            cityView.Settlements[0].Districts.Add(new()
            {
                DistrictType = "Extension", DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter",
                TileIndex = 27 * 76 + 48, Column = 48, Row = 27
            });
            cityView.Settlements[0].Districts.Add(new()
            {
                DistrictType = "Extension", DefinitionName = "Extension_Base_Money", LocalizedName = "Market Quarter",
                TileIndex = 28 * 76 + 50, Column = 50, Row = 28
            });
            cityView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 40, Name = "Eltanin", OwnerEmpireIndex = 0, SettlementGuid = 818UL, SettlementStatus = "City"
            });
            cityView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 27 * 76 + 48, Column = 48, Row = 27, TerritoryIndex = 40, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Base_Industry", VisibilityState = "LiveVisible" },
                new() { TileIndex = 28 * 76 + 50, Column = 50, Row = 28, TerritoryIndex = 40, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Base_Money", VisibilityState = "LiveVisible" }
            };

            string typoPreview = LiveMapDatabase.ExecuteMapCity(cityView, "818", previewItem: "Extension_Base_Research", compact: true);
            Assert(typoPreview.Contains("CatalogReason=UnknownDefinition", StringComparison.Ordinal) &&
                   typoPreview.Contains("Extension_Base_Science", StringComparison.Ordinal),
                $"FB#107 typo Extension_Base_Research must suggest exact engine ID Extension_Base_Science. Got:\n{typoPreview}");

            // (c) FB#110: freeOnly=true with 0 Free hexes & 2 Overbuild hexes must relabel EngineTotal -> EngineUnfilteredTotal and emit CandidatesShownAfterFilter=0
            string freeOnlyPreview = LiveMapDatabase.ExecuteMapCity(cityView, "818", previewItem: "Extension_Base_Science", compact: true, freeOnly: true);
            Assert(freeOnlyPreview.Contains("CandidatesShownAfterFilter=`0`", StringComparison.Ordinal) &&
                   freeOnlyPreview.Contains("EngineUnfilteredTotal=`2` (all ReplacesBuilt overbuilds; 0 Free hexes)", StringComparison.Ordinal) &&
                   !freeOnlyPreview.Contains("EngineTotal=`2`", StringComparison.Ordinal),
                $"FB#110 freeOnly=true with FreeHexes=0 must disambiguate EngineUnfilteredTotal. Got:\n{freeOnlyPreview}");

            // (d) FB#108: inspect_definition(resource) normalizes ResourceNN & revealed localized names to LuxuryNN/StrategicNN, never leaks unrevealed Strategics
            var resView = BuildBaseEra1View();
            resView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic01", LocalizedName = "Horses", IsStrategic = true, HasAppeared = true },
                new() { Name = "Strategic06", LocalizedName = "Oil", IsStrategic = true, HasAppeared = false },
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, HasAppeared = true }
            };
            var (reqLux, errLux, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Resource12" }, resView);
            Assert(errLux == null && reqLux != null && reqLux.DefinitionName == "Luxury12",
                $"FB#108 Resource12 must normalize to Luxury12. Got: {reqLux?.DefinitionName}, err={errLux}");
            var (reqSage, errSage, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Sage" }, resView);
            Assert(errSage == null && reqSage != null && reqSage.DefinitionName == "Luxury12",
                $"FB#108 revealed localized name Sage must normalize to Luxury12. Got: {reqSage?.DefinitionName}");
            var (reqStrat, errStrat, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Resource01" }, resView);
            Assert(errStrat == null && reqStrat != null && reqStrat.DefinitionName == "Strategic01",
                $"FB#108 Resource01 must normalize to Strategic01. Got: {reqStrat?.DefinitionName}");
            // Anti-Cheat FoW check: unrevealed Oil (`HasAppeared=false`) must NOT resolve from localized name "Oil"
            var (reqOil, _, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Oil" }, resView);
            Assert(reqOil != null && reqOil.DefinitionName == "Oil",
                $"FB#108 anti-FoW guard: unrevealed Oil must NOT leak Strategic06! Got: {reqOil?.DefinitionName}");

            var (_, failResMsg) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false, DefinitionType = "resource", DefinitionName = "Strategic01",
                FailureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType
            }, resView);
            Assert(failResMsg.Contains("`Luxury12` (Sage)", StringComparison.Ordinal) &&
                   failResMsg.Contains("Strategic resources (`Strategic01`..`Strategic08`", StringComparison.Ordinal) &&
                   !failResMsg.Contains("Oil", StringComparison.Ordinal),
                $"FB#108 resource failure must explain Luxury-only inspection & list revealed Luxury IDs without unrevealed Oil. Got:\n{failResMsg}");

            // (e) FB#109: map_hex marks Ocean/Unsettleable territory (AnyClaimableTile=False) clearly AND hidden-tools summary prioritizes found_outpost
            var ocView = BuildBaseEra1View();
            ocView.Meta.WorldWidth = 76;
            ocView.Meta.WorldHeight = 46;
            ocView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 1, Name = "Dutharad", IsOcean = true, IsIsland = true, AnyClaimableTile = false, OwnerEmpireIndex = -1, SettleInfluenceCost = 31f
            });
            ocView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 23 * 76 + 51, Column = 51, Row = 23, TerritoryIndex = 1, TerrainType = "TerrainType_Forest", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };
            string hexOut = LiveMapDatabase.ExecuteMapHex(ocView, 51, 23, null, null, 0);
            Assert(hexOut.Contains("Unclaimed(suitability unknown)", StringComparison.Ordinal) && !hexOut.Contains("Unsettleable"),
                $"FB#109 map_hex must not infer territorial suitability. Got:\n{hexOut}");

            var fakeExcluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["agent_action"] = "NoStealthAgents",
                ["air_command"] = "NoAirUnits",
                ["cancel_wonder"] = "NoClaimedWonder",
                ["congress_action"] = "NoCongress",
                ["consulate_action"] = "NoEmbassy",
                ["found_outpost"] = "NoExploredUnclaimedLandTerritory"
            };
            string hiddenSummary = ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(fakeExcluded, null, maxEntries: 3, maxChars: 600);
            Assert(hiddenSummary.Contains("`found_outpost`=NoExploredUnclaimedLandTerritory", StringComparison.Ordinal),
                $"FB#109 hidden-tools summary must prioritize found_outpost ahead of Era 5-6 tools so it is not buried in (+N more). Got:\n{hiddenSummary}");

            // (f) FB#111: Cultures panel reconciles raw Score persistence vs 0/3 Star reset & L1=Min(EraBase, ScoreAtEntry+Delta1) without adding non-native preview numbers
            string cultPanel = EnginePanelInspector.InspectPanel(BuildBaseEra1View(), "cultures", null);
            Assert(cultPanel.Contains("do NOT reset to 0 on Era advance", StringComparison.Ordinal) &&
                   cultPanel.Contains("L1 = Min(EraBase, ScoreAtEntry + Delta1)", StringComparison.Ordinal) &&
                   cultPanel.Contains("native UI does not preview next-Era numeric thresholds", StringComparison.Ordinal),
                $"FB#111 cultures panel must state exact IL Era-advance threshold formula cleanly. Got:\n{cultPanel}");
        });

        Run("201. Patrol #116 (FB#112-#114): Bilateral RefusedMyTreaty/Agreement Demand Terms Enrichment + Honest Fallback, and Memphis Ruin (site-specific build time) & Snapshot Free-Hex Honesty", () =>
        {
            // (a) FB#112 & FB#114: IncomingDemandProjector enriches RefusedMyTreaty/RefusedMyAgreement from mutually-known bilateral proposals (zero FoW leak!)
            var projector = new IncomingDemandProjector();
            var e1View = BuildBaseEra1View();
            e1View.Meta.EmpireIndex = 1;
            e1View.Meta.Turn = 83;
            e1View.Meta.BridgeVersion = "0.6.3";
            e1View.Meta.GameId = "legacy-proposal";
            e1View.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 3, DiplomaticState = "Peace" });
            // E1 proposed Alliance to E3 on T81 -> E3 refused -> E1 demanded RefusedMyTreaty on T82 (Bridge v0.6.3 left TargetGainParamName="")
            projector.RecordOutgoingProposal(1, 3, "ProposeAllianceTreaty", 81, e1View);
            e1View.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 1, InitiatorEmpireIndex = 1, TargetEmpireIndex = 3,
                GrievanceType = "RefusedMyTreaty", Status = "Valid",
                TargetGainType = "DiplomaticAction", TargetGainParamName = "", TurnCreated = 82
            });

            var e3View = BuildBaseEra1View();
            e3View.Meta.EmpireIndex = 3;
            e3View.Meta.Turn = 83;
            e3View.Meta.BridgeVersion = e1View.Meta.BridgeVersion;
            e3View.Meta.GameId = e1View.Meta.GameId;
            e3View.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true },
                    new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true },
                    new() { Action = "StallForTime", IsAvailable = true, CanAfford = true }
                }
            });

            projector.SyncAndProjectAll(new Dictionary<int, EmpireCompleteHumanView> { [1] = e1View, [3] = e3View });
            Assert(e3View.Diplomacy.Demands.Count == 1 && e3View.Diplomacy.Demands[0].TargetGainParamName == "ForceSignAlliance",
                $"FB#112 projector must enrich E1->E3 RefusedMyTreaty with ForceSignAlliance. Got: {e3View.Diplomacy.Demands.FirstOrDefault()?.TargetGainParamName}");
            Assert(e1View.Diplomacy.Demands[0].TargetGainParamName == "ForceSignAlliance",
                $"FB#114 projector must also enrich initiator E1's own outbound Demand. Got: {e1View.Diplomacy.Demands[0].TargetGainParamName}");

            string e3DipPanel = EnginePanelInspector.InspectPanel(e3View, "diplomacy", null);
            Assert(e3DipPanel.Contains("Terms=`ForceSignAlliance` (forces signing an Alliance Treaty", StringComparison.Ordinal) &&
                   !e3DipPanel.Contains("Deadline=unreported", StringComparison.Ordinal),
                $"FB#112/#114 diplomacy panel must display concrete forced Alliance terms without misleading Deadline=unreported. Got:\n{e3DipPanel}");

            // Honest fallback when no prior proposal record exists (e.g. demand created before restart/hot-swap)
            var fallbackView = BuildBaseEra1View();
            fallbackView.Meta.EmpireIndex = 2;
            fallbackView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 3, DiplomaticState = "Peace" });
            fallbackView.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 2, InitiatorEmpireIndex = 2, TargetEmpireIndex = 3,
                GrievanceType = "RefusedMyAgreement", Status = "Valid",
                TargetGainType = "DiplomaticAction", TargetGainParamName = "", TurnCreated = 82
            });
            string fbDipPanel = EnginePanelInspector.InspectPanel(fallbackView, "diplomacy", null);
            Assert(fbDipPanel.Contains("Terms=`Refused Bilateral Agreement`", StringComparison.Ordinal) &&
                   fbDipPanel.Contains("Bridge v0.6.3 omits `DemandGain.GainParam`", StringComparison.Ordinal),
                $"FB#114 fallback for unenriched RefusedMyAgreement must honestly explain Bridge v0.6.3 GainParam gap. Got:\n{fbDipPanel}");

            // (b) FB#113: flag the ruin site and use engine timing without assuming a fixed discount.
            var ruinView = BuildBaseEra1View();
            ruinView.Meta.WorldWidth = 76;
            ruinView.Meta.WorldHeight = 46;
            ruinView.Settlements[0].SettlementGuid = 818UL;
            ruinView.Settlements[0].Name = "Memphis";
            ruinView.Settlements[0].MainTerritoryIndex = 40;
            ruinView.Settlements[0].Districts.Add(new()
            {
                DistrictType = "Ruin", DefinitionName = "Ruin", TileIndex = 33 * 76 + 48, Column = 48, Row = 33
            });
            ruinView.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Industry",
                LocalizedName = "Makers Quarter",
                Category = "ExtensionDistrict",
                IsAvailable = true,
                ProductionCost = 445f,
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 33 * 76 + 48, Column = 48, Row = 33, TerritoryIndex = 40 }
                }
            });
            ruinView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 40, Name = "Eltanin", OwnerEmpireIndex = 0, SettlementGuid = 818UL, SettlementStatus = "City"
            });
            ruinView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 33 * 76 + 48, Column = 48, Row = 33, TerritoryIndex = 40, TerrainType = "TerrainType_Forest", VisibilityState = "LiveVisible" }
            };

            string ruinPreview = LiveMapDatabase.ExecuteMapCity(ruinView, "818", previewItem: "Extension_Base_Industry", compact: true);
            Assert(ruinPreview.Contains(", Ruin]", StringComparison.Ordinal) &&
                   ruinPreview.Contains("EngineBuildTime:Unknown", StringComparison.Ordinal) &&
                   !ruinPreview.Contains("-25%", StringComparison.Ordinal),
                $"FB#113 map_city must tag Ruin candidate (48,33) without fabricating a discount. Got:\n{ruinPreview}");
            var ruinItem = ruinView.Settlements[0].AvailableConstructions.Last();
            ruinItem.ValidPlacementTiles[0].BuildTime = 11;
            string liveRuin = LiveMapDatabase.ExecuteMapCity(ruinView, "818", previewItem: ruinItem.DefinitionName, compact: true);
            Assert(liveRuin.Contains("EngineBuildTime:11", StringComparison.Ordinal),
                $"FB#113 map_city must display the current site-specific build time. Got:\n{liveRuin}");

            // When all snapshot tiles are queued (0 unqueued in AI snapshot), cities panel must NOT claim only ReplacesBuilt overbuilds exist
            ruinView.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = "Extension_Base_Industry", TargetTileIndex = 33 * 76 + 48, TargetColumn = 48, TargetRow = 33
            });
            string citiesMenu = EnginePanelInspector.InspectPanel(ruinView, "cities", "818");
            Assert(citiesMenu.Contains("snapshot can omit newly valid Free/`Ruin` hexes & `ReplacesBuilt` overbuilds", StringComparison.Ordinal) &&
                   !citiesMenu.Contains("`0` unqueued Free hexes in snapshot —call", StringComparison.Ordinal),
                $"FB#113 cities panel must honestly warn turn-start AI snapshot can omit Free/Ruin hexes as well as overbuilds. Got:\n{citiesMenu}");
        });

        Run("202. Patrol #117 (P0 BLOCKING FB#117/#119 + FB#115/#116 + FB#118): Live WaitTurn Siege Deadlock Unblock, Idle Stale-Overtime Suppression, and ConstructionInsideBattle Queue Banner", () =>
        {
            // (a) P0 BLOCKING FB#117 & FB#119: Live Thebes siege (battleId=3196, SiegeState="WaitTurn", BattleState="Siege",
            // CanLaunchAssault=True, CanLaunchSortie=True, Role="Besieger") MUST allow siege_command(assault|continue|abandon)
            // and MUST NEVER deadlock with ERROR [SiegeInActiveAssault]!
            var siegeDeadlockView = BuildBaseEra1View();
            siegeDeadlockView.Meta.EmpireIndex = 2;
            siegeDeadlockView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                BattleGuid = 3196UL,
                SiegeGuid = 3197UL,
                ViewerBattleSlot = 0,
                SettlementGuid = 1009UL,
                SettlementName = "Thebes",
                SiegeState = "WaitTurn",
                ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                CanLaunchAssault = true,
                CanLaunchSortie = true,
                WaitingForBesiegerFirstAction = false,
                SiegeWorksStock = 5f,
                SiegeWorksMax = 6f,
                SiegeEngineFailureFlags = "None",
                BesiegersCombatStrength = 607f,
                DefendersCombatStrength = 215f,
                IsVisibleToViewer = true
            });
            siegeDeadlockView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 3196UL,
                ViewerBattleSlot = 0,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false,
                ArenaSize = 197,
                CurrentRound = -1,
                MaximumRoundCount = 18,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                BattleColumn = 46,
                BattleRow = 27
            });

            var liveDec = EnginePanelInspector.EvaluateLiveSiegeDecision(siegeDeadlockView.Military.ActiveSieges[0], siegeDeadlockView);
            Assert(liveDec.AllowedSiegeCommands.Contains("assault") &&
                   liveDec.AllowedSiegeCommands.Contains("continue") &&
                   liveDec.AllowedSiegeCommands.Contains("abandon"),
                $"FB#117/#119 live WaitTurn siege must allow assault|continue|abandon. Got: [{string.Join("|", liveDec.AllowedSiegeCommands)}]");

            var assaultCmd = new GameActionCommandDto
            {
                ActionId = "c_siege_assault",
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3196", ["decision"] = "assault" }
            };
            var continueCmd = new GameActionCommandDto
            {
                ActionId = "c_siege_continue",
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3196", ["decision"] = "continue" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(assaultCmd, siegeDeadlockView) == null,
                $"FB#117/#119 siege_command(assault) on live WaitTurn siege MUST PASS pre-flight! Got: {SimulationOrderToolHandler.ValidateAgainstLiveState(assaultCmd, siegeDeadlockView)}");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(continueCmd, siegeDeadlockView) == null,
                $"FB#117/#119 siege_command(continue) on live WaitTurn siege MUST PASS pre-flight! Got: {SimulationOrderToolHandler.ValidateAgainstLiveState(continueCmd, siegeDeadlockView)}");

            var siegeAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", siegeDeadlockView);
            Assert(siegeAvail.IsAvailable,
                $"FB#117/#119 siege_command must mount for live WaitTurn siege. Got: {siegeAvail.Reason}");

            string milPanel = EnginePanelInspector.InspectPanel(siegeDeadlockView, "military", null);
            Assert(milPanel.Contains("siege_command(battleId=\"3196\", action=<continue|assault|abandon>)", StringComparison.Ordinal),
                $"FB#117/#119 military panel must list concrete AllowedSiege commands for WaitTurn siege. Got:\n{milPanel}");

            // Defender role on WaitTurn siege allows continue|sortie (never assault/abandon)
            siegeDeadlockView.Meta.EmpireIndex=3;
            siegeDeadlockView.Military.ActiveSieges[0].ViewerRole = BattleActionPolicy.ViewerRoleDefender;
            var defSortieCmd = new GameActionCommandDto
            {
                ActionId = "c_def_sortie",
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3196", ["decision"] = "sortie" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(defSortieCmd, siegeDeadlockView) == null,
                "FB#117/#119 defender sortie on WaitTurn siege must pass pre-flight.");

            // Genuine active Assault battle (BattleState="Deployment") MUST STILL trigger SiegeInActiveAssault!
            siegeDeadlockView.Meta.EmpireIndex=2;
            siegeDeadlockView.Military.ActiveSieges[0].ViewerRole = BattleActionPolicy.ViewerRoleBesieger;
            siegeDeadlockView.Military.ActiveSieges[0].SiegeState = "Assault";
            siegeDeadlockView.Military.ActiveBattles[0].BattleState = "Deployment";
            string? activeAssaultErr = SimulationOrderToolHandler.ValidateAgainstLiveState(assaultCmd, siegeDeadlockView);
            Assert(activeAssaultErr != null && activeAssaultErr.Contains("ERROR [SiegeInActiveAssault]"),
                $"Active Deployment assault combat must STILL block siege_command with SiegeInActiveAssault. Got: {activeAssaultErr}");

            // (b) FB#115 & FB#116: State="Idle" army with stale ActionOverTimeInfo residue (`1/9`, Rem=1) MUST NOT emit
            // bogus ATTACKER BUSY warning, Action=Idle(1/9) tag, or ArmyAlreadyRansacking pre-flight rejection!
            var idleOvertimeView = BuildBaseEra1View();
            idleOvertimeView.Meta.EmpireIndex = 2;
            idleOvertimeView.Meta.WorldWidth = 76;
            idleOvertimeView.Military.OwnArmies.Clear();
            var army1961 = new ArmyCompleteState
            {
                ArmyGuid = 1961UL, OwnerEmpireIndex = 2, Column = 43, Row = 25, TileIndex = 25 * 76 + 43,
                State = "Idle", ActiveOvertimeAction = "1/9", OvertimeRemainingTurns = 1, CombatStrength = 145f, MovementSpeed = 5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 3116UL, MovementRatio = 1f, HealthRatio = 1f, CombatStrength = 29f } }
            };
            idleOvertimeView.Military.OwnArmies.Add(army1961);
            Assert(!EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(army1961, idleOvertimeView),
                "FB#115/#116 State=Idle with stale RemainingTurns=1 must NOT be flagged busy!");
            string idleMilPanel = EnginePanelInspector.InspectPanel(idleOvertimeView, "military", null);
            Assert(!idleMilPanel.Contains("Action=`Idle", StringComparison.Ordinal),
                $"FB#115/#116 military panel must not render stale Action=`Idle (1/9)` on Idle armies. Got:\n{idleMilPanel}");
            string bpIdle = InspectionAndMetaToolHandler.FormatBattlePreviewResult(
                idleOvertimeView, army1961,
                new BattlePreviewDto { Succeeded = true, DefenderGuid = 1288UL, DefenderKind = "District", BattleTileIndex = 25 * 76 + 44, BattleColumn = 44, BattleRow = 25 },
                1961UL);
            Assert(!bpIdle.Contains("ATTACKER BUSY / OVERTIME ACTION WARNING", StringComparison.Ordinal),
                $"FB#115/#116 battle_preview must NOT emit ATTACKER BUSY warning for State=Idle army! Got:\n{bpIdle}");

            // (c) FB#118: Memphis (not besieged itself) with ConstructionInsideBattle explains overlapping battle arena & marks paused ETA/Buyout
            var memBattleView = BuildBaseEra1View();
            memBattleView.Meta.EmpireIndex = 3;
            memBattleView.Settlements[0].SettlementGuid = 818UL;
            memBattleView.Settlements[0].Name = "Memphis";
            memBattleView.Settlements[0].Status = "City";
            memBattleView.Settlements[0].Yields.Industry = 120f;
            memBattleView.Settlements[0].ActiveSiege = null;
            memBattleView.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter",
                TargetTileIndex = 33 * 76 + 48, TargetColumn = 48, TargetRow = 33,
                ProductionCost = 353f, InvestedProduction = 240.6f, BuyoutMoneyCost = 394f, FailureFlags = "ConstructionInsideBattle"
            });
            memBattleView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 3196UL, BattleType = "Siege", BattleState = "Siege", IsFinished = false,
                BattleColumn = 46, BattleRow = 27, ArenaSize = 197, AttackerEmpireIndex = 2, DefenderEmpireIndex = 3,
                ViewerTurn = new BattleViewerTurnDto { VisibleArenaTiles = new List<int> { 33 * 76 + 48 } }
            });
            string memCitiesPanel = EnginePanelInspector.InspectPanel(memBattleView, "cities", "818");
            Assert(memCitiesPanel.Contains("[Queue Paused — `ConstructionInsideBattle`]", StringComparison.Ordinal) &&
                   memCitiesPanel.Contains("battleId=3196", StringComparison.Ordinal) &&
                   memCitiesPanel.Contains("ArenaSize=197", StringComparison.Ordinal) &&
                   memCitiesPanel.Contains("[paused while blocked]", StringComparison.Ordinal) &&
                   memCitiesPanel.Contains("MoneyBuyout=`394` [blocked]", StringComparison.Ordinal),
                $"FB#118 Memphis cities panel must explain ConstructionInsideBattle overlapping battleId=3196 and mark paused ETA/Buyout. Got:\n{memCitiesPanel}");
        });

        Run("203. Patrol #118 (FB#122/#123): Bridge v0.6.3 WaitTurn Zombie Siege Pruning (BattleIndex==-1, Post-Peace, Dead Besiegers) + Live Wartime WaitTurn Preservation", () =>
        {
            // (a) Exact T92 E2 WaitTurn pool-tail zombie: ViewerBattleSlot = -1, ActiveBattles=[], Rel=Peace, stale CanLaunchAssault=true/CanLaunchSortie=true
            var t92E2 = BuildBaseEra1View();
            t92E2.Meta.EmpireIndex = 2;
            t92E2.Meta.WorldWidth = 76;
            t92E2.Military.ActiveBattles.Clear();
            t92E2.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                DiplomaticState = "Peace",
                IsAtWar = false
            });
            var zombieWaitTurnE2 = new SiegeSummaryDto
            {
                SiegeGuid = 3197UL,
                BattleGuid = 3196UL,
                ViewerBattleSlot = -1,
                SettlementGuid = 1009UL,
                SettlementName = "Thebes",
                SiegeState = "WaitTurn",
                ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                CanLaunchAssault = true,
                CanLaunchSortie = true,
                SiegeWorksStock = 4f,
                SiegeWorksMax = 6f,
                BesiegingArmyGuids = new List<ulong> { 1919UL },
                IsVisibleToViewer = true
            };
            t92E2.Military.ActiveSieges.Add(zombieWaitTurnE2);

            Assert(EnginePanelInspector.IsBridgeV063ZombieSiege(zombieWaitTurnE2, t92E2),
                "FB#122/#123 T92 E2 WaitTurn zombie (ViewerBattleSlot = -1, ActiveBattles=[], Peace, stale CanLaunchAssault=true) MUST be classified as zombie!");
            var zombieAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", t92E2);
            Assert(!zombieAvail.IsAvailable,
                $"FB#122/#123 WaitTurn zombie must NOT mount siege_command. Got: {zombieAvail}");
            var continueCmd = new GameActionCommandDto
            {
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3196", ["decision"] = "continue" }
            };
            string? zombiePreflight = SimulationOrderToolHandler.ValidateAgainstLiveState(continueCmd, t92E2);
            Assert(zombiePreflight != null && zombiePreflight.Contains("ERROR [UnknownBattle]", StringComparison.Ordinal),
                $"FB#122/#123 unpruned WaitTurn zombie must fail preflight with UnknownBattle (not pass through to engine Invalid). Got: {zombiePreflight}");
            string milPanelZ = EnginePanelInspector.InspectPanel(t92E2, "military", null);
            Assert(!milPanelZ.Contains("battleId=\"3196\"", StringComparison.Ordinal),
                $"FB#122/#123 military panel must suppress WaitTurn zombie siege 3196. Got:\n{milPanelZ}");
            int prunedE2 = EnginePanelInspector.PruneBridgeV063ZombieSieges(t92E2);
            Assert(prunedE2 == 1 && t92E2.Military.ActiveSieges.Count == 0,
                $"FB#122/#123 PruneBridgeV063ZombieSieges must remove WaitTurn zombie from ActiveSieges (removed={prunedE2}).");

            // (b) Signature 2 standalone: Defender-side WaitTurn post-peace zombie even if BattleIndex == 0
            var t92E3 = BuildBaseEra1View();
            t92E3.Meta.EmpireIndex = 3;
            t92E3.Military.ActiveBattles.Clear();
            t92E3.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                DiplomaticState = "Peace",
                IsAtWar = false
            });
            var zombiePeaceDefender = new SiegeSummaryDto
            {
                SiegeGuid = 3197UL,
                BattleGuid = 3196UL,
                ViewerBattleSlot = 0,
                SettlementGuid = t92E3.Settlements[0].SettlementGuid,
                SettlementName = "Thebes",
                SiegeState = "WaitTurn",
                ViewerRole = BattleActionPolicy.ViewerRoleDefender,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                CanLaunchAssault = true,
                CanLaunchSortie = true,
                IsVisibleToViewer = true
            };
            t92E3.Military.ActiveSieges.Add(zombiePeaceDefender);
            t92E3.Settlements[0].ActiveSiege = zombiePeaceDefender;
            Assert(EnginePanelInspector.IsBridgeV063ZombieSiege(zombiePeaceDefender, t92E3),
                "FB#122/#123 Signature 2: post-peace WaitTurn siege with no unfinished battle must be pruned even if BattleIndex==0!");
            int prunedE3 = EnginePanelInspector.PruneBridgeV063ZombieSieges(t92E3);
            Assert(prunedE3 == 2 && t92E3.Military.ActiveSieges.Count == 0 && t92E3.Settlements[0].ActiveSiege == null,
                $"FB#122/#123 PruneBridgeV063ZombieSieges must clear both ActiveSieges and Settlement.ActiveSiege (removed={prunedE3}).");

            // (c) Signature 3 standalone: T93 E2 dead-besieger WaitTurn zombie (1919 disbanded, no unfinished battle)
            var t93Dead = BuildBaseEra1View();
            t93Dead.Meta.EmpireIndex = 2;
            t93Dead.Military.ActiveBattles.Clear();
            t93Dead.Military.OwnArmies.Clear();
            var zombieDeadBesieger = new SiegeSummaryDto
            {
                SiegeGuid = 3197UL,
                BattleGuid = 3196UL,
                ViewerBattleSlot = 0,
                SettlementGuid = 1009UL,
                SettlementName = "Thebes",
                SiegeState = "WaitTurn",
                ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                CanLaunchAssault = true,
                CanLaunchSortie = true,
                BesiegingArmyGuids = new List<ulong> { 1919UL },
                IsVisibleToViewer = true
            };
            Assert(EnginePanelInspector.IsBridgeV063ZombieSiege(zombieDeadBesieger, t93Dead),
                "FB#123 Signature 3: WaitTurn siege whose viewer BesiegingArmyGuids are all dead/disbanded with no unfinished battle must be pruned!");

            // (d) Live wartime WaitTurn siege (e.g. T93 E2 battleId=3557) MUST remain fully active and commandable!
            var liveWar = BuildBaseEra1View();
            liveWar.Meta.EmpireIndex = 2;
            liveWar.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                DiplomaticState = "War",
                IsAtWar = true
            });
            var liveWaitTurn = new SiegeSummaryDto
            {
                SiegeGuid = 3558UL,
                BattleGuid = 3557UL,
                ViewerBattleSlot = 0,
                SettlementGuid = 1009UL,
                SettlementName = "Thebes",
                SiegeState = "WaitTurn",
                ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                CanLaunchAssault = true,
                CanLaunchSortie = true,
                SiegeWorksStock = 2f,
                SiegeWorksMax = 6f,
                BesiegingArmyGuids = new List<ulong> { 1961UL },
                IsVisibleToViewer = true
            };
            liveWar.Military.ActiveSieges.Add(liveWaitTurn);
            liveWar.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 3557UL,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 3
            });
            Assert(!EnginePanelInspector.IsBridgeV063ZombieSiege(liveWaitTurn, liveWar),
                "Genuine live wartime WaitTurn siege (ActiveBattle unfinished, ViewerBattleSlot = 0, War) must NEVER be pruned!");
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", liveWar).IsAvailable,
                "Genuine live wartime WaitTurn siege must mount siege_command!");
            var liveAssaultCmd = new GameActionCommandDto
            {
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3557", ["decision"] = "assault" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(liveAssaultCmd, liveWar) == null,
                "Genuine live wartime WaitTurn siege assault must pass preflight!");
        });

        Run("204. Patrol #119 (FB#124/#125): Siege Assault BattleState=Confirmation Routing Hint Parity & AlreadyConfirmed OrderBattleConfirmation Guard", () =>
        {
            // (a) FB#124: Siege battle that entered State=Confirmation (BattleType="Siege", BattleState="Confirmation")
            // MUST route to battle_command (NEVER "resolve ONLY via siege_command(..., op=...)") in view_panel(military)!
            var e3AssaultView = BuildBaseEra1View();
            e3AssaultView.Meta.EmpireIndex = 3;
            e3AssaultView.Meta.BridgeVersion = "0.6.17";
            e3AssaultView.Meta.WorldWidth = 76;
            var assaultBattle = new BattleCompleteState
            {
                BattleGuid = 3557UL,
                ViewerBattleSlot = 0,
                BattleType = "Siege",
                BattleState = BattleActionPolicy.StateConfirmation,
                IsFinished = false,
                CurrentRound = -1,
                MaximumRoundCount = 18,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                DefenderConfirmationReady = false,
                ViewerTurn = new() {EmpireIndex=3,BattleState="Confirmation",ViewerRole="Defender",
                    OwnGroupRole="Defender",OwnConfirmationReady=false,
                    OwnContenderVerified=true,CanConfirmNow=true,ForceAIControl=false,
                    CanRequestInstantResolveNow=true,CanSetAiControlNow=false,CanRetreatNow=true},
                CanHumanInstantResolve = true,
                BattleColumn = 46,
                BattleRow = 27,
                BattleTileIndex = 27 * 76 + 46,
                AttackerRetreatFailures = "None",
                DefenderRetreatFailures = "None"
            };
            e3AssaultView.Military.ActiveBattles.Add(assaultBattle);
            string e3MilPanel = EnginePanelInspector.InspectPanel(e3AssaultView, "military", null);
            Assert(!e3MilPanel.Contains("resolve ONLY via `siege_command", StringComparison.Ordinal) &&
                   !e3MilPanel.Contains("op=<", StringComparison.Ordinal) &&
                   e3MilPanel.Contains("`battle_command(battleId=\"3557\", action=<instant|confirm|retreat>)`", StringComparison.Ordinal) &&
                   e3MilPanel.Contains("YourConfirmReady=`False`", StringComparison.Ordinal) &&
                   !e3MilPanel.Contains("ConfirmReady=(Atk=", StringComparison.Ordinal),
                $"FB#124 military panel for Siege in State=Confirmation must route Defender to battle_command (never siege_command op=). Got:\n{e3MilPanel}");

            // Waiting Siege state (BattleType="Siege", BattleState="Siege") MUST route to siege_command using action= (never op=)!
            var waitingSiegeBattle = new BattleCompleteState
            {
                BattleGuid = 3557UL, BattleType = "Siege", BattleState = BattleActionPolicy.StateSiege, IsFinished = false,
                AttackerEmpireIndex = 2, DefenderEmpireIndex = 3, BattleColumn = 46, BattleRow = 27,
                ViewerTurn = new() {EmpireIndex=3,BattleState="Siege",ViewerRole="Defender",
                    OwnContenderVerified=true,CanContinueSiegeNow=true,WantsToContinueSiege=false}
            };
            // Use the matching snapshot for this earlier phase, including its live legal actions.
            var waitingView = BuildBaseEra1View();
            waitingView.Meta.EmpireIndex = 3;
            waitingView.Meta.BridgeVersion = "0.6.17";
            waitingView.Military.ActiveBattles.Add(waitingSiegeBattle);
            waitingView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                BattleGuid = 3557UL, SiegeState = "WaitTurn", ViewerRole = BattleActionPolicy.ViewerRoleDefender,
                BesiegerEmpireIndex = 2, DefenderEmpireIndex = 3, CanLaunchSortie = false
            });
            string waitHint = EnginePanelInspector.FormatBattleCommandRoutingHint(waitingSiegeBattle, waitingView);
            Assert(waitHint.Contains("siege_command(battleId=\"3557\", action=<continue>)", StringComparison.Ordinal) &&
                   !waitHint.Contains("op=<", StringComparison.Ordinal),
                $"FB#124 waiting Siege state must route to siege_command with action= (not op=). Got: {waitHint}");

            // (b) FB#125. Read the attacker's own state, never the defender's projection.
            var e2ConfirmedView = BuildBaseEra1View();
            e2ConfirmedView.Meta.EmpireIndex = 2;
            e2ConfirmedView.Meta.BridgeVersion = "0.6.17";
            var confirmedBattle = new BattleCompleteState
            {
                BattleGuid = 3557UL, BattleType="Siege", BattleState="Confirmation",
                AttackerEmpireIndex=2, DefenderEmpireIndex=3, AttackerConfirmationReady=true,
                CanHumanInstantResolve=true,
                ViewerTurn=new(){EmpireIndex=2,BattleState="Confirmation",ViewerRole="Attacker",
                    OwnContenderVerified=true,CanConfirmNow=false,CanRequestInstantResolveNow=false,
                    CanSetAiControlNow=false,ForceAIControl=false}
            };
            e2ConfirmedView.Military.ActiveBattles.Add(confirmedBattle);
            var e2Dec = EnginePanelInspector.EvaluateLiveBattleDecision(confirmedBattle, 2, siegeCommandAvailable: true);
            Assert(!e2Dec.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm) &&
                   !e2Dec.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandInstant) &&
                   string.IsNullOrEmpty(e2Dec.RecommendedAction) &&
                   e2Dec.DisallowedBattleCommandReasons.GetValueOrDefault(BattleActionPolicy.BattleCommandConfirm) == "AlreadyConfirmed",
                $"FB#125 no second confirmation or instant resolution may be proposed. Got: {BattleActionPolicy.FormatEcho(e2Dec)}");

            var dupConfirmCmd = new GameActionCommandDto
            {
                ActionType = "confirm_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3557" }
            };
            string? dupConfirmErr = SimulationOrderToolHandler.ValidateAgainstLiveState(dupConfirmCmd, e2ConfirmedView);
            Assert(dupConfirmErr != null &&
                   dupConfirmErr.Contains("Reason=AlreadyConfirmed", StringComparison.Ordinal) &&
                   !dupConfirmErr.Contains("action=\"instant\"", StringComparison.Ordinal),
                $"FB#125 pre-flight must reject duplicate confirm when AttackerConfirmationReady=True without selecting a substitute. Got: {dupConfirmErr}");

            // The player already picked a confirmation response.
            var instantCmd = new GameActionCommandDto
            {
                ActionType = "instant_resolve_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3557" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(instantCmd, e2ConfirmedView) != null,
                "FB#125 confirmation cannot be changed into an instant order.");

            var e2Locks = MandatoryDecisionService.EvaluateAll(e2ConfirmedView);
            var battleLock = e2Locks.FirstOrDefault(d => d.Category == "ActiveBattle");
            Assert(battleLock != null &&
                   !battleLock.ShortPromptLine.Contains("\"confirm\"", StringComparison.Ordinal) &&
                   !battleLock.IsHardEngineLock && !battleLock.ShortPromptLine.Contains("\"instant\"", StringComparison.Ordinal) &&
                   battleLock.ShortPromptLine.Contains("YourConfirm=`AlreadyConfirmed`", StringComparison.Ordinal),
                $"FB#125 the waiting notice must omit both confirmation choices. Got: {battleLock?.ShortPromptLine}");

            // The observed assault transition does not authorize another order.
            var beforeSiegeView = BuildBaseEra1View();
            beforeSiegeView.Meta.EmpireIndex = 2;
            var assaultCmd = new GameActionCommandDto
            {
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "3557", ["decision"] = "assault" }
            };
            var (assaultOk, assaultMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2, assaultCmd, new GameActionResultDto { Succeeded = true }, beforeSiegeView, e2ConfirmedView);
            Assert(assaultOk && assaultMsg.Contains("Confirmation", StringComparison.Ordinal) &&
                   !assaultMsg.Contains("action=\"instant\"", StringComparison.Ordinal) &&
                   !assaultMsg.Contains("action=\"confirm\"", StringComparison.Ordinal),
                $"FB#125 manage_siege(assault) must not issue a second confirmation. Got: {assaultMsg}");

            // Defender E3 (DefenderConfirmationReady=False) still retains confirm in AllowedBattle!
            var e3Dec = EnginePanelInspector.EvaluateLiveBattleDecision(assaultBattle, 3, siegeCommandAvailable: true);
            Assert(e3Dec.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm) &&
                   e3Dec.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandInstant),
                $"FB#125 unconfirmed Defender must still keep confirm + instant allowed. Got: {BattleActionPolicy.FormatEcho(e3Dec)}");
        });

        Run("205. Patrol #120 (FB#126/#127): Wartime OwnerHasDemand Freeze (No Contradictory WithdrawDemands Hint) & Bridge v0.6.3 ForceSurrender Notice + Anti-Self-Surrender Guard", () =>
        {
            // (a) FB#126: During War with pending own demand, diplomacy panel & [L2.9] must NOT print Treaty Lock / WithdrawDemands!
            var e3WarView = BuildBaseEra1View();
            e3WarView.Meta.EmpireIndex = 3;
            e3WarView.Meta.BridgeVersion = "0.6.3";
            e3WarView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Mississippians",
                DiplomaticState = "War",
                IsAtWar = true,
                MyWarSupport = 0,
                TheirWarSupport = 12,
                MyWarScore = 10,
                TheirWarScore = 25,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "WithdrawDemands", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" },
                    new() { Action = "ProposeInformationAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "OwnerHasDemand, WrongDiplomaticAction" },
                    new() { Action = "StartToFillSurrenderProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            string e3DipPanel = EnginePanelInspector.InspectPanel(e3WarView, "diplomacy", "2");
            Assert(!e3DipPanel.Contains("Treaty Lock (`OwnerHasDemand`)", StringComparison.Ordinal) &&
                   !e3DipPanel.Contains("call `diplomacy(empireId=2, action=\"WithdrawDemands\")`", StringComparison.Ordinal) &&
                   e3DipPanel.Contains("Wartime Demand Freeze (`GrievanceLockedAtWar`)", StringComparison.Ordinal),
                $"FB#126 wartime diplomacy panel must replace contradictory OwnerHasDemand/WithdrawDemands lock with Wartime Demand Freeze. Got:\n{e3DipPanel}");
            var (e3Prompt, _) = TurnPromptAssembler.Assemble(e3WarView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!e3Prompt.Contains("Treaty Lock (`OwnerHasDemand`)", StringComparison.Ordinal) &&
                   e3Prompt.Contains("Wartime Demand Freeze (`GrievanceLockedAtWar`)", StringComparison.Ordinal),
                "FB#126 wartime [L2.9] must not suggest WithdrawDemands while AT WAR.");
            var withdrawWarCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "WithdrawDemands" }
            };
            string? withdrawErr = SimulationOrderToolHandler.ValidateAgainstLiveState(withdrawWarCmd, e3WarView);
            Assert(withdrawErr != null && withdrawErr.Contains("engine-locked while AT WAR", StringComparison.Ordinal),
                $"FB#126 WithdrawDemands at war must explain wartime lock. Got: {withdrawErr}");

            // Loser E3 (MyWS=0, TheirWS=12, StartToFillSurrenderProposition=True) mounts surrender_terms cleanly!
            var e3SurAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", e3WarView);
            Assert(e3SurAvail.IsAvailable && e3SurAvail.Reason == "CanOfferVoluntarySurrenderAsLoser",
                $"FB#127 0-WS losing side must be able to mount surrender_terms for voluntary surrender. Got: {e3SurAvail}");

            // (b) FB#127: Winning E2 (MyWS=12, TheirWS=0, AllowToForceOtherToSurrender=True, StartToFillSurrenderProposition=True) on v0.6.3:
            var e2WinView = BuildBaseEra1View();
            e2WinView.Meta.EmpireIndex = 2;
            e2WinView.Meta.BridgeVersion = "0.6.3";
            e2WinView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "War",
                IsAtWar = true,
                MyWarSupport = 12,
                TheirWarSupport = 0,
                MyWarScore = 25,
                TheirWarScore = 10,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "StartToFillSurrenderProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "AllowToForceOtherToSurrender", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            // Must NOT mount loser-side surrender_terms on winner (anti-self-surrender guard!)
            var e2SurAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", e2WinView);
            Assert(!e2SurAvail.IsAvailable,
                $"FB#127 Bridge v0.6.3 must NOT mount loser-side surrender_terms on winning side without active proposition! Got: {e2SurAvail}");
            // Diplomacy panel & [L2.9] MUST display factual Force Surrender v0.6.3 limitation notice!
            string e2DipPanel = EnginePanelInspector.InspectPanel(e2WinView, "diplomacy", "3");
            Assert(e2DipPanel.Contains("[Force Surrender Engine-Unlocked — Bridge v0.6.3 Limitation]", StringComparison.Ordinal) &&
                   e2DipPanel.Contains("AllowToForceOtherToSurrender", StringComparison.Ordinal) &&
                   e2DipPanel.Contains("WHITE PEACE ONLY", StringComparison.Ordinal),
                $"FB#127 winner diplomacy panel must clearly explain Bridge v0.6.3 Force Surrender limitation. Got:\n{e2DipPanel}");
            var (e2Prompt, _) = TurnPromptAssembler.Assemble(e2WinView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(e2Prompt.Contains("[Force Surrender Engine-Unlocked — Bridge v0.6.3 Limitation]", StringComparison.Ordinal),
                "FB#127 winner [L2.9] must display Bridge v0.6.3 Force Surrender limitation notice.");
            // Pre-flight rejects winner accidentally calling op="propose" on v0.6.3!
            var winSelfSurCmd = new GameActionCommandDto
            {
                ActionType = "configure_surrender_terms",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "propose" }
            };
            string? winSurErr = SimulationOrderToolHandler.ValidateAgainstLiveState(winSelfSurCmd, e2WinView);
            Assert(winSurErr != null && winSurErr.Contains("ERROR [BridgeV063ForceSurrenderUnavailable]", StringComparison.Ordinal),
                $"FB#127 winner calling configure_surrender_terms(propose) on v0.6.3 must be blocked to prevent self-surrender. Got: {winSurErr}");
        });

        Run("206. Patrol #121 (FB#128-#131): battle_preview InvalidTarget Live Diagnostics (Fortified District/Locked/Cliff) + EliminationCountdown & War-Occupied CityCap HUD Parity", () =>
        {
            // (a) FB#128: Target army 1961 @(48,28) standing on built City/Borough District Extension_Base_Military
            var bpView = BuildBaseEra1View();
            bpView.Meta.EmpireIndex = 3;
            bpView.Meta.WorldWidth = 76;
            bpView.Military.OwnArmies.Clear();
            bpView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3885UL, OwnerEmpireIndex = 3, Column = 49, Row = 28, TileIndex = 28 * 76 + 49,
                MovementSpeed = 4f, Units = new List<UnitCompleteState> { new() { UnitGuid = 3884UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            bpView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1961UL, OwnerEmpireIndex = 2, Column = 48, Row = 28, TileIndex = 28 * 76 + 48
            });
            bpView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 28 * 76 + 49, Column = 49, Row = 28, TerritoryIndex = 40, Elevation = 5, DistrictName = "Extension_Base_CityCenter"
            });
            bpView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 28 * 76 + 48, Column = 48, Row = 28, TerritoryIndex = 46, Elevation = 4, DistrictName = "Extension_Base_Military"
            });
            string diagDistrict = InspectionAndMetaToolHandler.FormatBattlePreviewInvalidTargetDiagnostics(
                bpView, 3885UL, new BattlePreviewRequestDto { ArmyGuid = 3885UL, TargetArmyGuid = 1961UL, TargetTileIndex = 28 * 76 + 48 });
            Assert(diagDistrict.Contains("Extension_Base_Military", StringComparison.Ordinal) &&
                   diagDistrict.Contains("CheckBattleCombinations", StringComparison.Ordinal) &&
                   diagDistrict.Contains("targetX=48, targetY=28", StringComparison.Ordinal),
                $"FB#128 InvalidTarget diagnostics must identify fortified City/Borough District and suggest targetX/targetY. Got:\n{diagDistrict}");

            // Locked attacker + sheer cliff diagnostics
            bpView.Military.OwnArmies[0].IsLocked = true;
            bpView.Military.OwnArmies[0].ViewerBattleSlot = 0;
            bpView.Map.ExploredHexTiles[1].Elevation = 2; // |5 - 2| = 3 >= 2 sheer cliff
            string diagLockedCliff = InspectionAndMetaToolHandler.FormatBattlePreviewInvalidTargetDiagnostics(
                bpView, 3885UL, new BattlePreviewRequestDto { ArmyGuid = 3885UL, TargetArmyGuid = 1961UL, TargetTileIndex = 28 * 76 + 48 });
            Assert(diagLockedCliff.Contains("LOCKED in active combat", StringComparison.Ordinal) &&
                   diagLockedCliff.Contains("Sheer elevation cliff", StringComparison.Ordinal),
                $"FB#128 InvalidTarget diagnostics must also flag locked attacker and sheer cliffs. Got:\n{diagLockedCliff}");

            // (b) FB#129/#130/#131: E3 with 0 Settlements, 0 Armies, EliminationCountdown=4, CityCountingTowardCap=2/4
            var elimView = BuildBaseEra1View();
            elimView.Meta.EmpireIndex = 3;
            elimView.Meta.IsAlive = true;
            elimView.Meta.EliminationCountdown = 4;
            elimView.Meta.IsEliminationCountdownActive = true;
            elimView.Settlements.Clear();
            elimView.Military.OwnArmies.Clear();
            elimView.Economy.CityCountingTowardCap = 2;
            elimView.Economy.CityCap = 4;
            elimView.Economy.MoneyNet = 0f;
            elimView.Economy.InfluenceNet = 0f;

            var (elimPrompt, _) = TurnPromptAssembler.Assemble(elimView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(elimPrompt.Contains("[ELIMINATION COUNTDOWN ACTIVE]", StringComparison.Ordinal) &&
                   elimPrompt.Contains("EliminationCountdown = 4", StringComparison.Ordinal) &&
                   !elimPrompt.Contains("WarOccupiedCitiesStillCounted", StringComparison.Ordinal) &&
                   !elimPrompt.Contains("yields are genuinely 0.0/t", StringComparison.Ordinal),
                "A missing UI count cannot be reconstructed from cap usage, roster size or output.");

            string elimEcon = EnginePanelInspector.InspectPanel(elimView, "economy", null);
            Assert(elimEcon.Contains("EliminationCountdown = 4", StringComparison.Ordinal) &&
                   !elimEcon.Contains("WarOccupiedCitiesStillCounted", StringComparison.Ordinal),
                "A city cap gap became an inferred loss.");

            elimView.Economy.CityCounts=new(){SettlementCount=0,CityCount=0,OccupiedCityCount=2,CapturedCityCount=0};
            string elimCities = EnginePanelInspector.InspectPanel(elimView, "cities", null);
            Assert(elimCities.Contains("[0 Controlled Settlements]", StringComparison.Ordinal) &&
                   elimCities.Contains("EliminationCountdown = 4", StringComparison.Ordinal) &&
                   elimCities.Contains("occupation=2", StringComparison.Ordinal) &&
                   elimCities.Contains("CityCountingTowardCap=2/4", StringComparison.Ordinal),
                $"The empty cities panel must show the actual UI countdown, occupation and cap. Got {elimCities}");

            // The native countdown is inactive at -1. A genuine zero remains active until the elimination check.
            var normalView = BuildBaseEra1View();
            normalView.Meta.EliminationCountdown = -1;
            var (normalPrompt, _) = TurnPromptAssembler.Assemble(normalView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!normalPrompt.Contains("[ELIMINATION COUNTDOWN ACTIVE]", StringComparison.Ordinal),
                "Normal alive empire with EliminationCountdown=-1 must NEVER emit ELIMINATION COUNTDOWN ACTIVE banner.");
        });
    }
}
