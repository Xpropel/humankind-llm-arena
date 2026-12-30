using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV050AndPatrolRegressionTests(Action<string, Action> Run)
    {
        Run("26. Bridge v0.5.0 Anti-Cheat Enforcement: Block Debug Force*/FirstMeet Diplomatic & Congress Cheat Actions", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.AffinityOrientation = "Diplomat";
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                DiplomaticState = "Peace",
                MyLeverageStock = 100f
            };
            string[] cheatDipActions =
            {
                "ForceWhitePeace", "ForceSignAlliance", "ForceSignEndWar", "DeclareForcedWar",
                "AllowToForceOtherToSurrender", "AllowToForceOtherToSurrenderToAlly", "FirstMeet"
            };
            foreach (string cheat in cheatDipActions)
            {
                Assert(!ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, rel, new DiplomaticActionOptionDto
                {
                    Action = cheat, IsAvailable = true, CanAfford = true
                }), $"IsHumanActionableDiplomaticOption must NEVER surface debug cheat action `{cheat}`.");

                var (dErr, dCmd) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "ac1", "diplomacy", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["empireId"] = "1",
                        ["action"] = cheat
                    }, view);
                Assert(dCmd == null && dErr != null && dErr.Contains("AntiCheatRejected"),
                    $"diplomacy tool must reject debug cheat action `{cheat}` with AntiCheatRejected. Got err={dErr}");
            }

            // Congress tool must ONLY produce whitelisted human InternationalAction values
            var (cgErr, cgCmd) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "cg1", "congress_action", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "ForceUnlockCivicVote"
                }, view);
            Assert(cgCmd == null && cgErr != null && cgErr.Contains("InvalidCongressOp"),
                $"congress_action must reject non-whitelisted ForceUnlock* ops. Got err={cgErr}");
        });

        Run("27. Bridge v0.5.0 Dynamic Tool Pruning: Zero Era 1 Bloat + Clean Mounting & Legacy v0.3.0 Fallback", () =>
        {
            var baseV = BuildBaseEra1View();
            baseV.Meta.BridgeVersion = "0.5.0";

            // Baseline Era 1 empire with 1 city & no squadrons/consulate/congress/surrender -> none of the 6 specialized tools mount
            var basePal = TurnToolCatalog.EvaluateDynamicPalette(baseV, new HashSet<string>());
            foreach (string specialized in new[] { "city_admin", "air_command", "agent_action", "surrender_terms", "consulate_action", "congress_action" })
            {
                Assert(!basePal.ActiveToolNames.Contains(specialized),
                    $"Baseline Era 1 empire must NOT mount `{specialized}` (zero early-era token overhead).");
            }

            // Populate Era 5-6 / Diplomacy state -> all 6 specialized tools mount cleanly on v0.5.0
            baseV.Settlements[0].ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = true, Cost = 100, CurrencyType = "Money" };
            baseV.Military.OwnSquadrons.Add(new SquadronCompleteState { SquadronGuid = 9001, OwnerEmpireIndex = 0, UnitCount = 2 });
            baseV.Military.OwnArmies[0].IsLocked = false;
            baseV.Military.OwnArmies[0].IsIntelGatherer = true;
            baseV.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto { WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = 0, Status = "Draft" });
            baseV.Diplomacy.HasConsulate = true;
            baseV.Diplomacy.InternationalCongress.IsCivicVoteUnlocked = true;

            var fullPal = TurnToolCatalog.EvaluateDynamicPalette(baseV, new HashSet<string>());
            foreach (string specialized in new[] { "city_admin", "air_command", "agent_action", "surrender_terms", "consulate_action", "congress_action" })
            {
                Assert(fullPal.ActiveToolNames.Contains(specialized),
                    $"Era 5-6 / active-state empire on Bridge v0.5.0 MUST mount `{specialized}`.");
            }

            // Legacy BridgeVersion="0.3.0" automatically prunes v0.5.0-only tools while retaining surrender_terms
            baseV.Meta.BridgeVersion = "0.3.0";
            var legacyPal = TurnToolCatalog.EvaluateDynamicPalette(baseV, new HashSet<string>());
            foreach (string v050Only in new[] { "city_admin", "air_command", "agent_action", "consulate_action", "congress_action" })
            {
                Assert(!legacyPal.ActiveToolNames.Contains(v050Only),
                    $"Legacy BridgeVersion=0.3.0 must prune `{v050Only}` to prevent Unknown ActionType errors.");
            }
        });

        Run("28. Bridge v0.5.0 Data Forwarding Rendering: Trade Offers, Native Modifier Breakdowns, Tech Unlocks, Squadrons, Congress & Surrender Terms", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.5.0";
            view.Economy.InfluenceBreakdown.Add(new PropertyBreakdownLineDto { Label = "CityCapUpkeep", Gain = -10f });
            view.Settlements[0].StabilityBreakdown.Add(new PropertyBreakdownLineDto { Label = "GarrisonDistrict", Gain = 5f });
            view.Settlements[0].AbsorbableCities.Add(new MergeCityOptionDto { TargetCityGuid = 888, TargetCityName = "Ur", CanMergeNow = true, Cost = 450f, FailureFlags = "None" });
            view.Technology.AllTechnologies[0].ExactUnlocks.Add("Granary (Infrastructure_Food_01)");
            view.Technology.AllTechnologies[2].ExactUnlocks.Add("Lumber Yard (Infrastructure_Industry_01)");
            view.Military.OwnSquadrons.Add(new SquadronCompleteState { SquadronGuid = 7701, OwnerEmpireIndex = 0, Column = 20, Row = 15, SquadronState = "Idle", UnitCount = 2, CombatStrength = 65f, AttackRange = 12f });
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto { InstigatorEmpireIndex = 0, TargetEmpireIndex = 1, TargetTileIndex = 20 * 76 + 30, TargetColumn = 30, TargetRow = 20, Radius = 2, TurnLaunched = 12, TurnToTrigger = 13 });
            // Verify zeroed Amplitude PoolAllocator slots are cleanly filtered out across all pools!
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto { InstigatorEmpireIndex = 0, TargetEmpireIndex = 0, TargetTileIndex = 0, Radius = 0, TurnLaunched = 0, TurnToTrigger = 0 });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto { ArmyGuid = 0, TileIndex = 0, InitialDuration = 0, RemainingTurns = 0 });
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto { StealerEmpireIndex = 0, TileIndex = 0, SetupRemainingTurns = 0, IsStealing = true });
            view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto { WinnerEmpireIndex = 0, LoserEmpireIndex = 0, Status = "None" });
            view.WondersAndProjects.NationalProjects.Add(new NationalProjectDto { Guid = 9100, Family = "SpaceProgram", EmpireIndex = 0, Level = 2, TileIndex = 15 * 76 + 20, IsPlacedOnTerrain = true });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource03", ResourceName = "Resource03", LocalizedName = "Iron", IsStrategic = true, AvailableCount = 2, MoneyCost = 140f, IncreaseTradeFailures = "NoPath" }
                    }
                }
            });
            view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = 0, Status = "Proposed", WinnerWarScore = 120f,
                TerritoryTerms = new List<SurrenderTerritoryTermDto> { new() { TerritoryIndex = 9, WarCost = 45f, Connectivity = "NearBorder", FailureFlags = "None" } }
            });
            view.Diplomacy.InternationalCongress.IsCivicVoteUnlocked = true;
            view.Diplomacy.InternationalCongress.AnyActiveCivicVote = true;
            view.Diplomacy.InternationalCongress.ActiveCivicVote = new InternationalCivicVoteDto { CivicName = "Civic_PressFreedom", State = "Active", TurnBegin = 12, TurnEnd = 16 };

            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            string techPanel = EnginePanelInspector.InspectPanel(view, "research", null);
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            string dipPartner1 = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            string wonPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);

            Assert(econPanel.Contains("CityCapUpkeep") && econPanel.Contains("-10"), "Economy panel must render native InfluenceBreakdown.");
            Assert(cityPanel.Contains("GarrisonDistrict") && cityPanel.Contains("Ur"), "Cities panel must render native StabilityBreakdown and AbsorbableCities.");
            Assert(techPanel.Contains("Granary (Infrastructure_Food_01)"), "Research panel must render ExactUnlocks.");
            Assert(dipPartner1.Contains("NoPath") && dipPanel.Contains("Terr#9") && dipPanel.Contains("Civic_PressFreedom"),
                "Diplomacy panel must render ExternalTrade failure flags, Surrender TerritoryTerms, and Congress ActiveCivicVote.");
            Assert(milPanel.Contains("squadronId=7701") && milPanel.Contains("NUCLEAR STRIKE"), "Military panel must render OwnSquadrons and ActiveNuclearStrikes.");
            Assert(wonPanel.Contains("SpaceProgram"), "Wonders panel must render NationalProjects.");
        });

        Run("29. Bridge v0.5.0 Command Translations: CityAdmin, AirCommand, AgentAction, SurrenderTerms, Consulate, Congress, TradeCancel & DisbandUnits", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.5.0";
            view.Military.OwnArmies[0].Units.Add(new UnitCompleteState { UnitGuid = 502, DefinitionName = "LandUnit_Era1_Common_Warriors", MovementRatio = 1f, HealthRatio = 1f });

            var (e1, c1) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("d1", "army_upkeep",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["op"] = "disband", ["armyId"] = "501", ["units"] = "502" }, view);
            Assert(e1 == null && c1?.ActionType == "disband_units" && c1.Parameters["unitGuids"] == "502",
                $"v0.5.0 subset disband must route directly to disband_units (OrderDisbandUnits). Got {c1?.ActionType} err={e1}");

            var (e2, c2) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("a1", "air_command",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["op"] = "nuclear_strike", ["squadronId"] = "7701", ["units"] = "7702", ["x"] = "12", ["y"] = "8" }, view);
            Assert(e2 == null && c2?.ActionType == "nuclear_strike" && c2.Parameters["unitGuid"] == "7702",
                $"air_command(nuclear_strike) must map to nuclear_strike. Got {c2?.ActionType} err={e2}");

            var (e3, c3) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("ag1", "agent_action",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["op"] = "watch_city", ["armyId"] = "501", ["x"] = "10", ["y"] = "10", ["stop"] = "false" }, view);
            Assert(e3 == null && c3?.ActionType == "watch_city", $"agent_action(watch_city) failed: {e3}");

            var (e4, c4) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("ca1", "city_admin",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["op"] = "merge_city", ["cityId"] = "791", ["targetCityId"] = "888" }, view);
            Assert(e4 == null && c4?.ActionType == "merge_city" && c4.Parameters["cityToMergeGuid"] == "791" && c4.Parameters["targetCityGuid"] == "888",
                $"city_admin(merge_city) failed: {e4}");

            var (e5, c5) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("co1", "consulate_action",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["op"] = "leverage", ["empireId"] = "1", ["action"] = "LeverageReduceWarScore" }, view);
            Assert(e5 == null && c5?.ActionType == "leverage_action", $"consulate_action(leverage) failed: {e5}");

            var (e6, c6) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("tc1", "trade_buy",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["empireId"] = "1", ["op"] = "cancel", ["resource"] = "Resource03" }, view);
            Assert(e6 != null && c6 == null, "An AI-only license clearing command was offered to a player.");

            var (e7, c7) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("mr1", "minor_action",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["minorId"] = "5", ["op"] = "rent_army", ["armyId"] = "4401" }, view);
            Assert(e7 == null && c7?.ActionType == "rent_mercenary_army" && c7.Parameters["armyGuid"] == "4401", $"minor_action(rent_army) failed: {e7}");

            var (e8, c8) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("st1", "surrender_terms",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["empireId"] = "1", ["op"] = "propose", ["demands"] = "0" }, view);
            Assert(e8 == null && c8?.ActionType == "configure_surrender_terms" && c8.Parameters["demandIndices"] == "0", $"surrender_terms failed: {e8}");
            foreach (string flag in new[]{"true","false",""})
            {
                var (error,cmd)=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("money","surrender_terms",
                    new(){ ["empireId"]="1",["op"]="propose",["includeMoney"]=flag },view);
                Assert(error!=null && cmd==null,"An AI-only reparation switch translated to a player order.");
            }
        });

        Run("30. Turn 109-110 Feedback Fixes (#278-#280): Pure-Naval map_route Prose, CanLostAtSea Warning & Tool Handler Coverage Parity", () =>
        {
            var view = BuildBaseEra1View();
            int w = view.Meta.WorldWidth;
            var navalArmy = new ArmyCompleteState
            {
                ArmyGuid = 1984,
                OwnerEmpireIndex = 0,
                Column = 10,
                Row = 10,
                TileIndex = 10 * w + 10,
                TerritoryIndex = 50,
                CanMoveOnWater = true,
                IsOnWater = true,
                CanLostAtSea = true,
                SpawnType = "Naval",
                MovementSpeed = 6f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 1985, DefinitionName = "NavalUnit_Era1_Common_Pentekonter", LandSpeed = 0f, NavalSpeed = 6f, IsEmbarked = false, MovementRatio = 1f }
                }
            };
            view.Military.OwnArmies.Add(navalArmy);
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * w + 10, Column = 10, Row = 10, TerritoryIndex = 50, IsWater = true, TerrainType = "TerrainType_CoastalWater", MovementType = "CoastalWater", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 10 * w + 11, Column = 11, Row = 10, TerritoryIndex = 50, IsWater = true, TerrainType = "TerrainType_Ocean", MovementType = "DeepWater", NodeFlags = "CanGoThrough, Stoppable" }
            };

            string navalRoute = LiveMapDatabase.FormatRoutePreview(view, navalArmy, 11, 10, null);
            Assert(navalRoute.Contains("Naval WaterHexes=`1`") &&
                   navalRoute.Contains("DEEP WATER WARNING") &&
                   !navalRoute.Contains("embarking Land->Water"),
                $"Pure naval map_route must omit land-embarkation prose and surface DeepWater warning. Got:\n{navalRoute}");

            // Every single registered tool in TurnToolCatalog (except terminal end_turn) must be handled by a real ITurnToolHandler!
            var handlers = new HumankindArena.Orchestrator.Tools.ITurnToolHandler[]
            {
                new HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler(),
                new HumankindArena.Orchestrator.Tools.EditableQueueToolHandler(),
                new HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler()
            };
            var handledSet = handlers.SelectMany(h => h.HandledTools).ToHashSet(StringComparer.OrdinalIgnoreCase);
            handledSet.Add("end_turn");
            var unhandled = TurnToolCatalog.AllSpecs.Keys.Where(k => !handledSet.Contains(k)).ToList();
            Assert(unhandled.Count == 0, $"Every registered TurnToolCatalog tool must have a matching ITurnToolHandler! Unhandled: [{string.Join(", ", unhandled)}]");
        });

        Run("31. Patrol #1 (#284-#286, #289): Shared Wonder/Holy Site Participation Routing, Real Cost Normalization & InConstruction Pre-Flight", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Settlements[0].SettlementGuid = 846;
            view.Settlements[0].Name = "Kerma";
            view.Settlements[0].Yields.Industry = 217.5f;
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                Status = "InConstruction",
                IsInConstruction=true, IsClaimedByViewer=true, ClaimerEmpireIndex=0, ClaimedByEmpireIndex = 0
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                EmpireIndex = 0,
                TileIndex = 1663,
                Cost = 5600f,
                InvestedResource = 0f,
                Status = "InConstruction"
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_HolySite_Polytheism",
                LocalizedName = "Obelisk of the Gods",
                EmpireIndex = 0,
                TileIndex = 1563,
                Cost = 800f,
                InvestedResource = 0f,
                Status = "InConstruction"
            });
            var gzPart = new AvailableConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                Category = "EmpireWideConstructionParticipation",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 2147483.8f,
                ExactTurnsToBuild = 9874
            };
            var hsPart = new AvailableConstructionDto
            {
                DefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Polytheism",
                LocalizedName = "Obelisk of the Gods",
                Category = "EmpireWideConstructionParticipation",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 2147483.8f,
                ExactTurnsToBuild = 48696
            };
            view.Settlements[0].AvailableConstructions.Add(gzPart);
            view.Settlements[0].AvailableConstructions.Add(hsPart);

            var active = view.WondersAndProjects.EmpireWideConstructions;
            active[0].ParticipationDefinitionName = gzPart.DefinitionName;
            active[1].ParticipationDefinitionName = hsPart.DefinitionName;
            active[0].IsAllocated = active[1].IsAllocated = true;
            gzPart.IsSharedParticipation = hsPart.IsSharedParticipation = true;

            // (a) Participation items MUST NOT require map hexes (previous StartsWith("Extension_") bug hid Wonder participations!)
            Assert(!EnginePanelInspector.RequiresMapHex(gzPart) && !EnginePanelInspector.RequiresMapHex(hsPart),
                "EmpireWideConstructionParticipation items must NOT require map hexes!");

            // (b) Build menu and compact summary must surface both participations with real 0/5600 & 0/800 Ind (NOT 2147484!)
            string menu = EnginePanelInspector.FormatCitySelectableBuildMenu(view.Settlements[0], view);
            Assert(menu.Contains("Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe") &&
                   menu.Contains("0/5600") &&
                   menu.Contains("0/800") &&
                   !menu.Contains("2147484"),
                $"Build menu must show Shared Wonder/Holy Site participation with real cost (not 2147484). Got:\n{menu}");

            // (c) A participation is its own explicit order. A site name must never silently become one.
            foreach (var project in active)
            {
                RejectQueueInput(view,false,new() { ["op"]="shared",["cityId"]="846",["item"]=project.DefinitionName },
                    "SharedProjectUnavailable");
                var plan = Tools.EditableQueueToolHandler.MakeQueuePlan(view,"fund",new()
                {
                    ["op"]="shared",["cityId"]="846",["item"]=project.ParticipationDefinitionName
                },false);
                var cmd = plan.Orders.Single();
                Assert(cmd.ActionType=="participate_shared_project" && cmd.Parameters.Count==2 &&
                       cmd.Parameters["constructibleName"]==project.ParticipationDefinitionName &&
                       cmd.Parameters["settlementGuid"]=="846","Wrong participation payload.");
            }

            // (d) city_admin(unclaim_wonder) on InConstruction Wonder & city_admin(cancel_project) on Cultural Wonder must give clear pre-flight errors
            var (_, ucCmd) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "uc1", "city_admin", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "unclaim_wonder",
                    ["item"] = "Extension_ArtificialWonder_Era3_GreatZimbabwe"
                }, view);
            Assert(ucCmd != null, "city_admin(unclaim_wonder) should translate cleanly.");
            string? ucErr = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(ucCmd!, view);
            Assert(ucErr != null && ucErr.Contains("WonderAlreadyInConstruction") && ucErr.Contains("Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe"),
                $"unclaim_wonder pre-flight must reject InConstruction Wonder with exact shared participation command. Got: {ucErr}");

            var (_, cpCmd) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "cp1", "city_admin", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "cancel_project",
                    ["item"] = "Extension_ArtificialWonder_Era3_GreatZimbabwe"
                }, view);
            Assert(cpCmd==null,"Project cancellation must be unavailable at translation.");
            foreach(string op in new[] {"unclaim_wonder"})
            {
                var (bad,wrong) = Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("wrong","city_admin",
                    new() { ["cityId"]="846",["item"]=active[0].DefinitionName,["op"]=op },view);
                Assert(wrong==null && bad?.Contains("UnexpectedAdminParameter")==true,
                    "An empire project accepted an unrelated city selector.");
            }
        });

        Run("32. Patrol #1 (#282, #283, #290): Wonder +100 Fame, Real Effects, Pre-Claim Placement Info & Conditional [L2.8] Stock Flag", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.InfluenceStock = 1788f;
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 450f;
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe", FameReward = 100f,
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = true,
                ClaimFailureFlags = "None"
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_HangingGardensOfBabylon",
                LocalizedName = "Hanging Gardens of Babylon",
                Status = "InConstruction",
                ClaimedByEmpireIndex = 0,
                CanClaimNow = false,
                ClaimFailureFlags = "ArtificialWonderAlreadyClaimed"
            });

            // (a) [L2.8] must NOT print NotEnoughWonderCulturalStock when InfluenceStock (1788) >= Threshold (450)!
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            int l28Idx = prompt.IndexOf("## [L2.8]", StringComparison.Ordinal);
            Assert(l28Idx >= 0, "[L2.8] section must exist.");
            string l28Line = prompt.Substring(l28Idx, Math.Min(260, prompt.Length - l28Idx));
            Assert(!l28Line.Contains("NotEnoughWonderCulturalStock") && l28Line.Contains("OtherArtificialWonderAlreadyClaimed"),
                $"[L2.8] header must NOT emit NotEnoughWonderCulturalStock when InfluenceStock (1788) >= Threshold (450). Got:\n{l28Line}");

            // (b) view_panel(wonders) & map_city(previewItem=<unclaimed wonder>) must expose +100 Fame & placement prerequisite
            string wPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wPanel.Contains("+100` Fame") && wPanel.Contains("Luxury Resource Deposit"),
                $"view_panel(wonders) must expose +100 Fame and Luxury Resource Deposit placement requirement. Got:\n{wPanel}");

            string preClaimPreview = LiveMapDatabase.ExecuteMapCity(view, "791", "Extension_ArtificialWonder_Era3_GreatZimbabwe");
            Assert(preClaimPreview.Contains("Pre-Claim Info") && preClaimPreview.Contains("+100` Fame") && preClaimPreview.Contains("Walkable land hex"),
                $"map_city(previewItem=<unclaimed wonder>) must render Pre-Claim Info with +100 Fame & Placement Prerequisite. Got:\n{preClaimPreview}");

            // (c) Effect_ArtificialWonder_Era3_GreatZimbabwe descriptor (without Extension_ prefix) must resolve mechanical effect
            string? gzDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_ArtificialWonder_Era3_GreatZimbabwe", 220);
            if (gzDesc != null)
            {
                Assert(gzDesc.Contains("Money", StringComparison.OrdinalIgnoreCase) || gzDesc.Contains("Stability", StringComparison.OrdinalIgnoreCase),
                    $"Great Zimbabwe must resolve real Effect_ArtificialWonder_* mechanical effects. Got: {gzDesc}");
            }
        });

        Run("33. Patrol #1 (#281, #287, #288, #291, #292): Tier-0 Tenets, Independent People Combat Labels, 0-MP Notice, Civic Switch & Confirm Battle", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.EmpireIndex = 3;
            view.Military.OwnArmies[0].OwnerEmpireIndex = 3;
            view.Military.OwnArmies[0].IsLocked = false;
            view.Military.OwnArmies[0].Units[0].MovementRatio = 0f; // All armies at 0 MP
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2466,
                OwnerEmpireIndex = 4,
                IsMinorEmpireArmy = true, IsAnimal = false,
                Column = 42,
                Row = 13,
                TerritoryIndex = 38,
                CombatStrength = 78,
                HealthRatio = 1f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 2467, DefinitionName = "LandUnit_Era2_Common_Swordsmen" } }
            });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2518,
                BattleState = "Confirmation",
                BattleType = "Normal",
                AttackerEmpireIndex = 4,
                DefenderEmpireIndex = 3,
                DefenderConfirmationReady = false,
                ViewerTurn = new() { EmpireIndex=3, BattleState="Confirmation", ViewerRole="Defender",
                    OwnContenderVerified=true, CanConfirmNow=true, ForceAIControl=false,
                    CanRequestInstantResolveNow=false, CanSetAiControlNow=false },
                CanHumanInstantResolve = false,
                DefenderRetreatFailures = "RetreatedStatus"
            });
            view.Religion.StateReligionIndex = -1;
            view.Economy.TotalCitiesPopulation = 10;
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet02", LocalizedName = "Shamanism", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });

            // (a) Religion panel must display Tier-0 mechanical effects & Holy Site unlocks (#292)
            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("Obelisk of the Gods") && relPanel.Contains("Stone Circle") &&
                   (relPanel.Contains("Faith", StringComparison.OrdinalIgnoreCase)),
                $"view_panel(religion) must show Tier-0 Polytheism/Shamanism mechanical Faith effects & Holy Site unlocks. Got:\n{relPanel}");

            // (b) Independent People (Minor #4) must be labeled as Independent People across Battles, Diplomacy & Prompt (#288)
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipPanel.Contains("Independent People") && dipPanel.Contains("Minor #4"),
                $"view_panel(diplomacy) must explain Independent People (Minor #4) engaged in active combat. Got:\n{dipPanel}");

            var mand = MandatoryDecisionService.EvaluateAll(view);
            var battleMand = mand.FirstOrDefault(m => m.Category == "ActiveBattle");
            Assert(battleMand is {IsHardEngineLock:true} && battleMand.ShortPromptLine.Contains("Independent People") &&
                   battleMand.ShortPromptLine.Contains("\"confirm\"") && !battleMand.ShortPromptLine.Contains("\"ai\""),
                $"MandatoryDecisionService must identify Minor #4 as Independent People and only list available responses. Got: {battleMand?.ShortPromptLine}");

            // (c) [L2.9] must display 0-MP dynamic-pruning notice when all unlocked armies have 0 MP (#281 / updated #521)
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("0.0` MP. An adjacent attack can still be legal") && prompt.Contains("`move_army` remains available to queue/redirect next-turn `MultiTurnGoTo`"),
                "[L2.9] must explain that direct adjacent attacks can remain legal at 0.0 MP while move_army remains available for next-turn MultiTurnGoTo.");

            // (d) Civics panel must explain repeal_civic -> immediate enact_civic re-mount (#287)
            string civPanel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(civPanel.Contains("repeal_civic") && civPanel.Contains("dynamically re-mounts `enact_civic`"),
                "view_panel(civics) must document the repeal_civic -> immediate same-turn enact_civic choice-switch flow.");

            // (e) battle_command(action="confirm") must translate cleanly to confirm_battle (#291)
            var (bcErr, bcCmd) = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "bc1", "battle_command", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["battleId"] = "2518",
                    ["action"] = "confirm"
                }, view);
            Assert(bcErr == null && bcCmd?.ActionType == "confirm_battle" && bcCmd.Parameters["battleGuid"] == "2518",
                $"battle_command(action='confirm') must translate to confirm_battle. Err={bcErr}");
        });

        Run("34. Patrol #2 (#295, #297, #298, #301, #309): Civic Pure Ideology Shift, <=30% Unrest Boundary, CityCrisis Alert & Narrative Choice Status Expansion", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.PublicOrderCrisisThreshold = 30;
            view.Economy.PublicOrderEcstaticThreshold = 90;
            view.Settlements[0].SettlementGuid = 1930;
            view.Settlements[0].Name = "Carthage";
            view.Settlements[0].StabilityCurrent = 30f;
            view.Settlements[0].StabilityTarget = 30f;
            view.Settlements[0].CurrentPublicOrderState = "Unrest";
            view.Settlements[0].TargetPublicOrderState = "Unrest";
            view.Settlements[0].IsInCrisis = true;

            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Economy01",
                LocalizedName = "Fundamental Values",
                Status = "Available",
                CanEnactNow = true,
                Choices = new List<CivicChoiceDto>
                {
                    new() { ChoiceIndex = 0, Name = "Civics_Economy01_Choice01", LocalizedName = "Public Security", IdeologicalShift = "Order +3" },
                    new() { ChoiceIndex = 1, Name = "Civics_Economy01_Choice02", LocalizedName = "Public Happiness", IdeologicalShift = "Order -3" }
                }
            });
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_SyntheticPureIdeology",
                LocalizedName = "Synthetic Pure Ideology",
                Status = "Available",
                CanEnactNow = true,
                Choices = new List<CivicChoiceDto>
                {
                    new() { ChoiceIndex = 0, Name = "Civics_SyntheticPureIdeology_Choice01", LocalizedName = "Pure Principle", IdeologicalShift = "Order +1" }
                }
            });

            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = view.Meta.Turn,
                Category = "CityCrisis",
                DataType = "CityCrisisNotificationData",
                Summary = "CityCrisis [CityGUID=1930, TileIndex=295]",
                Fields = new Dictionary<string, string> { ["CityGUID"] = "1930", ["TileIndex"] = "295" }
            });

            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 2575,
                DefinitionName = "NarrativeEvent_Regular21",
                Title = "Pox on the Wind",
                Description = "Rumors of malady.",
                Choices = new List<NarrativeChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0,
                        Title = "Heed",
                        Description = "Restrict movement.",
                        IsAvailable = true,
                        EffectLines = new List<string> { "Status:Status_City_HighSecurity01 for 10t" },
                        IdeologyEffectSummary = "Order +5"
                    }
                }
            });

            // (a) Civics panel must surface clean Ideology Shift & Pure Ideological Shift label (#295, #297)
            string civPanel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(civPanel.Contains("[Ideology: Order +3]") && civPanel.Contains("Pure Ideological Shift"),
                $"view_panel(civics) must show clean Ideology shift and Pure Ideological Shift note. Got:\n{civPanel}");

            // (b) Narrative Event mandatory prompt must expand Status_City_HighSecurity01 into Stability/Industry modifiers (#309)
            var mand = MandatoryDecisionService.EvaluateAll(view);
            var neMand = mand.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(neMand != null && neMand.ShortPromptLine.Contains("Status_City_HighSecurity01") &&
                   neMand.ShortPromptLine.Contains("for 10t") &&
                   neMand.ShortPromptLine.Contains("[Ideology: Order +5]"),
                $"NarrativeEvent prompt must expand status effects, duration, and ideology shift. Got:\n{neMand?.ShortPromptLine}");

            // (c) [L2.4] <=30% Unrest & [L2.2] CityCrisis informational clarification (#298, #301)
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("IN UNREST (`<= 30%`") &&
                   prompt.Contains("Informational low-Stability Unrest alert on **Carthage**") &&
                   prompt.Contains("no popup decision required"),
                $"Turn prompt must display <=30% Unrest rule and clear CityCrisis explanation. Got snippet.");
        });

        Run("35. Patrol #2 (#293, #296, #302, #306, #310): LostAtSea Engine Counters & Live Manual Parity Checks", () =>
        {
            var view = BuildBaseEra1View();
            view.Military.OwnArmies[0].IsOnWater = true;
            view.Military.OwnArmies[0].CanLostAtSea = true;
            view.Military.OwnArmies[0].IsLostAtSea = true;
            view.Military.OwnArmies[0].IsLostAtSeaFatal = true;
            view.Military.OwnArmies[0].TurnsBeforeDyingInDeepWater = 1;
            view.Military.OwnArmies[0].LostAtSeaDamageRatio = 0.5f;
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = view.Meta.Turn,
                Category = "ArmyLostAtSea",
                Summary = "ArmyLostAtSea [TileIndex=200]"
            });

            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milPanel.Contains("LOST_AT_SEA") &&
                   milPanel.Contains("TurnsBeforeDyingInDeepWater=`1`") &&
                   milPanel.Contains("FatalNextTurn=`True`"),
                $"view_panel(military) must expose engine LostAtSea countdown & fatality flags. Got:\n{milPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("LOST_AT_SEA") &&
                   (prompt.Contains("TurnsBeforeDyingInDeepWater=1") || prompt.Contains("TurnsBeforeDyingInDeepWater=`1`")) &&
                   !prompt.Contains("2nd consecutive turn on `DeepWater`"),
                "[L2.9] & [L2.2] must show live LostAtSea countdown and avoid outdated hardcoded 2-turn claim.");

            string charter = repo.ReadChapter("00_core_rules_charter")?.MarkdownContent ?? "";
            Assert(charter.Contains("<= 30%") &&
                   charter.Contains("Net Money income (`MoneyNet`)") &&
                   charter.Contains("op=\"shared\", item=\"<ParticipationDefinitionName>\"") &&
                   charter.Contains("A participation at the head directs that city's production to the project"),
                "Manual 00 must cover Unrest, Merchant Star, exact shared funding and priority at the queue head.");
        });

        Run("36. Patrol #3 (#311, #313, #314): Active Settlement Statuses, Procession Pre-Flight, Non-Rounding GrowthStock & Outpost Camp Catalog", () =>
        {
            var view = BuildBaseEra1View();
            var city = view.Settlements[0];
            city.ProcessionAction = new SettlementActionDto
            {
                ActionName = "Procession",
                IsAvailable = false,
                Cost = 50,
                CurrencyType = "Money",
                FailureFlags = "ActionNotReady"
            };
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_City_Defiant",
                LocalizedName = "Defiant",
                RemainingTurns = 7,
                InitialDuration = 10,
                TurnWhenApplied = 116,
                State = "Active"
            });

            // Add Era 1+ Outpost Camp with GrowthStock=99.8/100 (must NOT round up to 100/100!) and empty build catalog
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2202,
                Name = "Fuyue",
                Status = "Camp",
                IsAbleToProduce = true,
                Column = 30,
                Row = 12,
                MainTerritoryIndex = 12,
                AttachedTerritoryIndices = new List<int> { 12 },
                Population = 0,
                PopulationLimit = 4,
                GrowthStock = 99.8f,
                GrowthLimit = 100f,
                GrowthNet = 2.1f,
                FoodProduced = 2.1f,
                Yields = new FimsDto { Food = 2.1f, Industry = 18.7f }
            });

            // (a) Procession pre-flight must explain ActionNotReady cooldown & non-cleansing effect instead of bare Invalid
            var (trErr, procCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "c_proc", "city_admin",
                new Dictionary<string, string> { ["cityId"] = "791", ["op"] = "procession" },
                view);
            Assert(trErr == null && procCmd != null, $"city_admin(op='procession') translation failed: {trErr}");
            string? procVal = SimulationOrderToolHandler.ValidateAgainstLiveState(procCmd!, view);
            Assert(procVal != null &&
                   procVal.Contains("SettlementActionUnavailable") &&
                   procVal.Contains("ActionNotReady") &&
                   procVal.Contains("does NOT purge"),
                $"Procession pre-flight must surface ActionNotReady and clarify non-cleansing rule. Got: {procVal}");

            // (b) FormatGrowthStock must never round 99.8/100 up to 100/100
            string gs = EnginePanelInspector.FormatGrowthStock(99.8f, 100f);
            Assert(gs == "99.8/100", $"FormatGrowthStock(99.8, 100) must return 99.8/100, got: {gs}");

            // (c) view_panel(cities) & [L2.4] must show Active Settlement Statuses, Unavailable City Admin Actions, 99.8/100, and Camp no-queue note
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(citiesPanel.Contains("Active Settlement Statuses") &&
                   citiesPanel.Contains("Status_City_Defiant") &&
                   citiesPanel.Contains("7/10") &&
                   citiesPanel.Contains("Unavailable City Admin Actions") &&
                   citiesPanel.Contains("ActionNotReady") &&
                   citiesPanel.Contains("Box `99.8/100`") &&
                   citiesPanel.Contains("no City Construction Queue"),
                $"view_panel(cities) missing Patrol #3 fields. Got:\n{citiesPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("Status_City_Defiant") &&
                   prompt.Contains("GrowthStock=`99.8/100`") &&
                   prompt.Contains("no City Construction Queue"),
                "[L2.4] must render ActiveStatuses, non-rounded 99.8/100 GrowthStock, and Camp no-queue note.");
        });

        Run("37. Patrol #3 (#316, #317, #318): City-Less Hostile Rebels NoCity Hint, Player-visible Competitive Deeds & Wonders Panel Blocker Clarity", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.InfluenceStock = 1110.7f;
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 450f;
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                Status = "InConstruction",
                ClaimedByEmpireIndex = 0,
                BuiltTileIndex = 1663,
                CanClaimNow = false,
                ClaimFailureFlags = "ArtificialWonderAlreadyClaimed",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe"
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe",
                EmpireIndex = 0,
                TileIndex = 1663,
                Cost = 5600f,
                InvestedResource = 0f,
                Status = "InConstruction"
            });
            view.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto
            {
                DefinitionName = "CompetitiveDeed_ContinentMapped",
                LocalizedName = "Ptolemy",
                DeedType = "ContinentMapped",
                InstanceIndex = 0,
                IsCompleted = true,
                WinnerEmpireIndex = 1,
                FameReward = 50f
            });
            view.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto
            {
                DefinitionName = "CompetitiveDeed_ContinentMapped",
                LocalizedName = "Ptolemy",
                DeedType = "ContinentMapped",
                InstanceIndex = 1,
                IsCompleted = false,
                WinnerEmpireIndex = -1,
                FameReward = 50f
            });
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "Rebels from the Celts",
                IsPeaceful = false,
                Status = "Active",
                RemainingLifeTurns = 12,
                PatronizeFailures = "NoCity",
                CurrentPermission = "None"
            });

            // (a) City-less hostile Rebels hint in view_panel(diplomacy) + pre-flight rejection
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipPanel.Contains("City-less hostile Rebels/Raiders (`NoCity`)") &&
                   dipPanel.Contains("no diplomacy or patronage actions"),
                $"view_panel(diplomacy) must clearly mark city-less hostile Rebels as combat/expiry only. Got:\n{dipPanel}");

            var (_, patCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "c_pat", "minor_action",
                new Dictionary<string, string> { ["op"] = "patronize", ["minorId"] = "4" },
                view);
            string? patVal = SimulationOrderToolHandler.ValidateAgainstLiveState(patCmd!, view);
            Assert(patVal != null && patVal.Contains("HostileRebelsNoDiplomacy"),
                $"patronize_minor on city-less hostile Rebels must return HostileRebelsNoDiplomacy. Got: {patVal}");

            // (b) view_panel(wonders) must allow simultaneous winners without invented ordinals, surface blocking Great Zimbabwe, and suppress NotEnoughWonderCulturalStock when Inf>=Threshold
            string wonPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wonPanel.Contains("Multiple empires can win on the same turn") &&
                   !wonPanel.Contains("[Target #") &&
                   !wonPanel.Contains("single-winner") &&
                   wonPanel.Contains("Your Active Claimed Wonder") &&
                   wonPanel.Contains("Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe") &&
                   !wonPanel.Contains("NotEnoughWonderCulturalStock"),
                $"view_panel(wonders) missing Patrol #3 Competitive Deed / Wonder blocker clarity. Got:\n{wonPanel}");

            // (c) Live manuals 00 & 05 must carry Camp no-queue, Rebels NoCity, and Competitive Deed eligibility clarifications
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string charter = repo.ReadChapter("00_core_rules_charter")?.MarkdownContent ?? "";
            string ch05 = repo.ReadChapter("05_technology_civics_religion_and_wonders")?.MarkdownContent ?? "";
            Assert(charter.Contains("no City Construction Queue") &&
                   charter.Contains("PatronizeFlags=NoCity") &&
                   ch05.Contains("Multiple empires can win on the same turn"),
                "Live manuals 00 and 05 must contain Patrol #3 deterministic rule clarifications.");
        });

    }
}
