using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_186_Plus(Action<string, Action> Run)
    {
        Run("186. Patrol #103 (FB#42-#50): Trade Sentinel Guard, Contact=Met/PartialyKnown, 0-MP AutoGoTo Clarity, Civic EnactCost Escalation, Criminal Slaves Inspect Hint, Upgrade NoMilitaryUnits Unblock, Mausoleum Land Terrain Check, and Refused Proposal Guard", () =>
        {
            // (a) FB#42 + FB#43/#45 + FB#50: Diplomacy panel sanitizes NoContact trade sentinels (-429496.8/-858993.5/-1644972.0),
            // displays Contact=Met + FoW-safe PartialyKnown unmet sighted empire, and never labels Status=Refused proposal as INCOMING mandatory!
            var vDip = BuildBaseEra1View();
            vDip.Meta.EmpireIndex = 1;
            vDip.Meta.NumberOfMajorEmpires = 4;
            vDip.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 2001UL, OwnerEmpireIndex = 3, Column = 20, Row = 10, TileIndex = 10 * 76 + 20, CombatStrength = 25f }
            };
            vDip.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", OtherFactionName = "Civilization_Era1_OlmecCivilization",
                    OtherEraIndex = 1, DiplomaticState = "Peace", TurnWhenStateBegun = 12, ActiveAgreements = "NonAggression",
                    PendingAgreementProposition = new DiplomaticPropositionDto
                    {
                        Category = "Cultural", Status = "Refused", InitiatorEmpireIndex = 0, SignerEmpireIndex = 1
                    },
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "IntroduceYourself", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" },
                        new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                    },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        TradeFailureFlags = "NoContactWithEmpire", RoadStatus = "None",
                        IsLuxuryTradeAllowed = false, IsStrategicTradeAllowed = false,
                        CurrentUpkeep = 0f, UpkeepPreview = 2147483.8f, IncreaseResourceUpkeep = 858993.5f,
                        BuyAllLuxuriesUpkeep = -429496.75f, BuyAllStrategicsUpkeep = 1644972.4f,
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new() { ResourceType = "Resource01", ResourceName = "Strategic01", LocalizedName = "Horses", IsStrategic = true, AvailableCount = 4, PurchasedCount = 0, MoneyCost = 10f, IncreaseTradeFailures = "NoContactWithEmpire" }
                        }
                    }
                }
            };
            string dipPanel = EnginePanelInspector.InspectPanel(vDip, "diplomacy", null);
            string dipPartner0 = EnginePanelInspector.InspectPanel(vDip, "diplomacy", "0");
            Assert(dipPanel.Contains("Contact=Met") &&
                   dipPanel.Contains("Partially-Known / Unmet Major Empires") && dipPanel.Contains("Empire #3") &&
                   dipPartner0.Contains("BuyAllUpkeep=`--`") && dipPartner0.Contains("ForecastUpkeep=`-- (No trade link)`") &&
                   !dipPanel.Contains("429496") && !dipPanel.Contains("858993") && !dipPanel.Contains("1644972") &&
                   !dipPartner0.Contains("429496") && !dipPartner0.Contains("858993") && !dipPartner0.Contains("1644972") &&
                   dipPanel.Contains("Recent Agreement Proposal") && dipPanel.Contains("Status=Refused") && dipPanel.Contains("already resolved; no response required") &&
                   !dipPanel.Contains("[INCOMING — Awaiting YOUR response]"),
                $"FB#42/#43/#50 diplomacy panel must sanitize trade sentinels, show Contact=Met & PartialyKnown E3, and never label Refused proposal as INCOMING mandatory. Got:\n{dipPanel}\nPartner0:\n{dipPartner0}");

            // Also verify [L2.9] prompt omits Status=Refused proposal and shows PartialyKnown E3 + 0-MP auto-GoTo clarity (FB#44)!
            vDip.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 700UL, OwnerEmpireIndex = 1, Column = 43, Row = 28, TileIndex = 28 * 76 + 43,
                    MovementSpeed = 5f, GoToDestinationTileIndex = 27 * 76 + 41, IsLocked = false,
                    Units = new() { new() { UnitGuid = 701UL, DefinitionName = "LandUnit_Era1_Common_Scouts", MovementRatio = 0f, LandSpeed = 5f } }
                }
            };
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (l29Prompt, _) = TurnPromptAssembler.Assemble(vDip, manuals, null, null, 0);
            var movementLine=l29Prompt.Split('\n').FirstOrDefault(x=>x.Contains("armyId=\"700\"")) ?? "";
            Assert(l29Prompt.Contains("Contact=`Met`") &&
                   l29Prompt.Contains("Partially-Known / Unmet Major Empires") &&
                   !l29Prompt.Contains("INCOMING AGREEMENT PROPOSAL") &&
                   movementLine.Contains("0 MP left. A GoTo destination is listed. Check turn-start auto-GoTo status") &&
                   !movementLine.Contains("already moved/spent") && !movementLine.Contains("GoTo is active."),
                $"FB#43/#44/#50 [L2.9] prompt must show Contact=Met, PartialyKnown unmet E3, 0-MP turn-start auto-GoTo note, and omit Refused proposal. Movement row {movementLine}");

            // FB#43/#45 validator: unmet E3 -> EmpireNotFormallyMet; met E0 IntroduceYourself -> already formally met + available actions!
            string? unmetErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "IntroduceYourself" }
            }, vDip);
            Assert(unmetErr != null && unmetErr.Contains("ERROR [EmpireNotFormallyMet]") && unmetErr.Contains("PartialyKnown"),
                $"FB#43 unmet diplomatic_action must return EmpireNotFormallyMet. Got: {unmetErr}");

            string? metIntroErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["action"] = "IntroduceYourself" }
            }, vDip);
            Assert(metIntroErr != null && metIntroErr.Contains("ALREADY formally met") && metIntroErr.Contains("ProposeEconomicalAgreement"),
                $"FB#45 IntroduceYourself on met empire must explain ALREADY formally met and list available actions. Got: {metIntroErr}");

            // (b) FB#46 + FB#47: Civics panel clarifies escalating EnactCost AND never falsely labels Criminal Slaves as having no direct yield modifier!
            var vCiv = BuildBaseEra1View();
            vCiv.Economy.InfluenceStock = 152f;
            vCiv.CultureAndCivics.EnactCivicInfluenceCost = 40f;
            vCiv.CultureAndCivics.CanAffordEnactCivic = true;
            vCiv.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Society01", LocalizedName = "Slaves", Status = "Available", CanEnactNow = true,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Society01_Choice01", LocalizedName = "Criminal Slaves", IdeologicalShift = "Order +3" }
                    }
                }
            };
            string civPanel = EnginePanelInspector.InspectPanel(vCiv, "civics", null);
            Assert(civPanel.Contains("recheck both prices after each decision") && !civPanel.Contains("each enacted civic immediately raises `EnactCost`") &&
                   civPanel.Contains("inspect_definition(definitionType=\"civic\", definitionName=\"Civics_Society01\", choiceName=\"Civics_Society01_Choice01\")") &&
                   !civPanel.Contains("[Pure Ideological Shift — no direct yield modifier]"),
                $"FB#46/#47 civics panel must direct the player to refresh the actual price and direct Criminal Slaves to inspect_definition instead of claiming no direct yield modifier. Got:\n{civPanel}");

            // FB#46 post-enactment diff verifier echoes Paid Inf AND updated NextCivicEnactCost!
            var vCivAfter = BuildBaseEra1View();
            vCivAfter.Economy.InfluenceStock = 112f;
            vCivAfter.CultureAndCivics.EnactCivicInfluenceCost = 68f;
            vCivAfter.CultureAndCivics.CanAffordEnactCivic = true;
            vCivAfter.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_Society01", LocalizedName = "Slaves", Status = "Enacted", ActiveChoiceName = "Civics_Society01_Choice01", LocalizedActiveChoiceName = "Criminal Slaves" }
            };
            var (civOk, civMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionType = "activate_civic", Parameters = new() { ["civicName"] = "Civics_Society01", ["choiceIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                vCiv, vCivAfter);
            Assert(civOk && civMsg.Contains("Net Influence change=`-40`") && civMsg.Contains("NextCivicEnactCost=`68` Inf"),
                $"FB#46 activate_civic diff verifier must echo observed net Influence change and updated NextCivicEnactCost. Got: {civMsg}");

            // (c) FB#48: Bridge v0.6.3 broken NoMilitaryUnits on non-empty Army 1443 MUST NOT pre-flight block upgrade_units,
            // must not print bogus LOCKED(NoMilitaryUnits), and failure echo surfaces missing Strategic Iron access cleanly!
            var vUpg = BuildBaseEra1View();
            vUpg.Economy.MoneyStock = 205.8f;
            vUpg.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic03", LocalizedName = "Iron", IsStrategic = true, HasAppeared = true, TotalAccessCount = 0 }
            };
            vUpg.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 1443UL, OwnerEmpireIndex = 0, Column = 15, Row = 10, TerritoryIndex = 34,
                    CanUpgradeAnyNow = false, UpgradeReadyUnitCount = 0, UpgradeCandidateUnitCount = 0,
                    UpgradeTotalCost = -1f, UpgradeFailureFlags = "NoMilitaryUnits", HasUpgradeRightHere = true,
                    Units = new()
                    {
                        new() { UnitGuid = 1442UL, DefinitionName = "LandUnit_Era1_Common_Warriors", HasUpgrade = true, CanUpgradeNow = true, UpgradeDefinitionName = "LandUnit_Era2_Common_Swordsmen", UpgradeCost = 45f }
                    }
                }
            };
            string? upgErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "upgrade_units",
                Parameters = new Dictionary<string, string> { ["entityGuid"] = "1443", ["unitGuids"] = "1442", ["upgradeNames"] = "LandUnit_Era2_Common_Swordsmen" }
            }, vUpg);
            Assert(upgErr == null, $"FB#48 pre-flight MUST NOT block upgrade_units on Bridge v0.6.3 broken NoMilitaryUnits artifact. Got: {upgErr}");
            string upgTag = EnginePanelInspector.FormatArmyUpgradeStatusTag(vUpg.Military.OwnArmies[0]);
            Assert(upgTag.Contains("CANDIDATES (1 unit(s), Cost=`45` Money") && !upgTag.Contains("NoMilitaryUnits"),
                $"FB#48 military panel must suppress bogus NoMilitaryUnits on non-empty army. Got: {upgTag}");
            string upgEcho = SimulationOrderToolHandler.FormatUpgradeFailureEcho(new Dictionary<string, string> { ["entityGuid"] = "1443" }, vUpg);
            Assert(upgEcho.Contains("MissingStrategicAccess=[Iron(Strategic03)]") &&
                   !upgEcho.Contains("NoMilitaryUnits") &&
                   !upgEcho.Contains("all units READY"),
                $"FB#48 FormatUpgradeFailureEcho must surface MissingStrategicAccess=[Iron(Strategic03)] without NoMilitaryUnits or 'all units READY'. Got: {upgEcho}");

            // (d) FB#49: Mausoleum at Halicarnassus pre-claim terrain check evaluates Walkable land hex (NOT Coastal Water / Lake!)
            var v49 = BuildBaseEra1View();
            v49.Meta.WorldWidth = 76; v49.Meta.WorldHeight = 40;
            var city49 = v49.Settlements[0];
            city49.SettlementGuid = 901UL; city49.Name = "San Lorenzo"; city49.MainTerritoryIndex = 35;
            city49.AttachedTerritoryIndices = new() { 35 };
            v49.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 7 * 76 + 17, Column = 17, Row = 7, TerritoryIndex = 35, IsWater = true, MovementType = "ShallowWater", TerrainType = "CoastalWater", NodeFlags = "Stoppable" },
                new() { TileIndex = 7 * 76 + 18, Column = 18, Row = 7, TerritoryIndex = 35, IsWater = false, MovementType = "Ground", TerrainType = "Grassland", NodeFlags = "Stoppable" }
            };
            v49.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era2_MausoleumAtHalicarnassus",
                    LocalizedName = "Mausoleum at Halicarnassus", EraIndex = 2, Status = "Unclaimed",
                    PlacementRequirements = "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex; No resource deposit",
                    TerrainRequirementSummary = "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex; No resource deposit",
                    RequiresCoastalWater = false, RequiresMountain = false, RequiresRiver = false, RequiresLuxuryDeposit = false
                }
            };
            string mausPreview = LiveMapDatabase.ExecuteMapCity(v49, "901", "Extension_ArtificialWonder_Era2_MausoleumAtHalicarnassus");
            Assert(mausPreview.Contains("Evaluated Prerequisite: `Walkable land hex`") &&
                   mausPreview.Contains("(18,7)[Terr#35]") &&
                   !mausPreview.Contains("Coastal Water / Lake hex adjacent to land") &&
                   !mausPreview.Contains("(17,7)"),
                $"FB#49 Mausoleum at Halicarnassus Own-Territory Terrain Check must evaluate Walkable land hex (18,7), NEVER CoastalWater (17,7). Got:\n{mausPreview}");
        });

        Run("187. Patrol #104 (FB#52-#58 + T40 E0 patronize_minor): Minor RemainingLife Rules, All 9 Minor Treaties with Influence Cost (No Money/6-Cap Bug), Hanging Gardens Land-Only Luxury Filter, and Post-Assimilate patronize_minor Guard", () =>
        {
            // (a) FB#52/#53/#56/#57/#58: view_panel(diplomacy) shows RemainingLife lifecycle rule, ALL 9 treaties (including L3 Puppet & Assimilate!) with Influence cost (NEVER Money!), and YourInfluenceStock!
            var vMinor = BuildBaseEra1View();
            vMinor.Economy.InfluenceStock = 269.0f;
            vMinor.Diplomacy.KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new()
                {
                    MinorEmpireIndex = 4, Name = "Nok", IsPeaceful = true, Status = "Zenith", RemainingLifeTurns = 12.4f,
                    MyPatronageStock = 76f, TotalPatronage = 106f, MyPatronageNet = 6f, MyPatronageShare = 0.717f,
                    PatronageLevelApplied = 2, CurrentPermission = "AllowInvestment", PatronizeFailures = "None",
                    EnactTreatyFailures = new()
                    {
                        "OpenContact=None", "TradingCharter=None", "MercenaryCharter=None", "ScienceCollaboration=None",
                        "ProfitSharing=NotEnoughInfluence", "PrivilegedContract=NotEnoughInfluence", "CulturalExchange=NotEnoughInfluence",
                        "Puppet=MinorPatronizationNotHighEnough, NotEnoughInfluence",
                        "Assimilate=MinorPatronizationNotHighEnough, NotEnoughInfluence"
                    },
                    EnactTreatyCosts = new() { 139f, 279f, 279f, 279f, 557f, 557f, 557f, 1114f, 1114f }
                }
            };
            string dipPanel = EnginePanelInspector.InspectPanel(vMinor, "minors", null);
            Assert(dipPanel.Contains("Independent Peoples Lifecycle (`Status` & `RemainingLife`)") &&
                   dipPanel.Contains("extends `RemainingLife`") &&
                   dipPanel.Contains("YourInfluenceStock=`269.0` Inf") &&
                   dipPanel.Contains("OpenContact(cost=`139` Inf)") &&
                   dipPanel.Contains("MercenaryCharter(cost=`279` Inf)") &&
                   dipPanel.Contains("Puppet(cost=`1114` Inf, flags=`MinorPatronizationNotHighEnough, NotEnoughInfluence`)") &&
                   dipPanel.Contains("Assimilate(cost=`1114` Inf, flags=`MinorPatronizationNotHighEnough, NotEnoughInfluence`)") &&
                   !dipPanel.Contains("cost=`139` Money") &&
                   !dipPanel.Contains("cost=`279` Money"),
                $"FB#52-#58 diplomacy panel must show RemainingLife lifecycle, YourInfluenceStock, and all 9 treaties (including L3 Puppet/Assimilate) in Inf (never Money). Got:\n{dipPanel}");

            // (b) FB#54: Hanging Gardens Own-Territory Terrain Check excludes CoastalWater luxury deposit (51,33) and keeps land luxury deposit (52,30)!
            var v54 = BuildBaseEra1View();
            v54.Meta.WorldWidth = 76; v54.Meta.WorldHeight = 40;
            var city54 = v54.Settlements[0];
            city54.SettlementGuid = 818UL; city54.Name = "Memphis"; city54.MainTerritoryIndex = 40;
            city54.AttachedTerritoryIndices = new() { 40 };
            v54.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, HasAppeared = true },
                new() { Name = "Luxury21", LocalizedName = "Pearls", IsStrategic = false, HasAppeared = true }
            };
            v54.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 33 * 76 + 51, Column = 51, Row = 33, TerritoryIndex = 40, IsWater = true, MovementType = "ShallowWater", TerrainType = "CoastalWater", PoiName = "POI_ResourceDeposit21" },
                new() { TileIndex = 30 * 76 + 52, Column = 52, Row = 30, TerritoryIndex = 40, IsWater = false, MovementType = "Ground", TerrainType = "Grassland", PoiName = "POI_ResourceDeposit12" }
            };
            v54.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_HangingGardensOfBabylon",
                    LocalizedName = "Hanging Gardens of Babylon", EraIndex = 1, Status = "Unclaimed",
                    PlacementRequirements = "Requires Luxury Resource Deposit; Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex",
                    TerrainRequirementSummary = "Requires Luxury Resource Deposit; Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex",
                    RequiresLuxuryDeposit = true
                }
            };
            string hgPreview = LiveMapDatabase.ExecuteMapCity(v54, "818", "Extension_ArtificialWonder_Era1_HangingGardensOfBabylon");
            Assert(hgPreview.Contains("Land Luxury Resource Deposit hex (non-water)") &&
                   hgPreview.Contains("(52,30)[Terr#40]") &&
                   !hgPreview.Contains("(51,33)"),
                $"FB#54 Hanging Gardens Own-Territory Terrain Check must exclude CoastalWater Pearls (51,33) and list only land Luxury (52,30). Got:\n{hgPreview}");

            // (c) T40 E0 patronize_minor pre-flight on assimilated minor (not in KnownMinorFactions) + InDecline minor + Assimilate diff auto-termination note!
            string? assimStreamErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "patronize_minor",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["investment"] = "None", ["currency"] = "Money" }
            }, vMinor);
            Assert(assimStreamErr != null &&
                   assimStreamErr.Contains("ERROR [MinorNotFoundOrAssimilated]") &&
                   assimStreamErr.Contains("ended automatically"),
                $"T40 E0 patronize_minor on assimilated minorId=5 must return MinorNotFoundOrAssimilated. Got: {assimStreamErr}");

            vMinor.Diplomacy.KnownMinorFactions[0].Status = "InDecline";
            string? declineErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "patronize_minor",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "4", ["investment"] = "Low", ["currency"] = "Money" }
            }, vMinor);
            Assert(declineErr != null && declineErr.Contains("ERROR [MinorEmpireInDecline]"),
                $"patronize_minor on InDecline minor must return MinorEmpireInDecline. Got: {declineErr}");

            var vBeforeAssim = BuildBaseEra1View();
            vBeforeAssim.Economy.InfluenceStock = 572.6f;
            vBeforeAssim.Diplomacy.KnownMinorFactions = new() { new() { MinorEmpireIndex = 5, Name = "Hurrians", CurrentPermission = "Assimilate",
                TerritoryIndices = new() { 819 }, EnactTreatyFailures = new() { "Assimilate=None" }, EnactTreatyCosts = new() { 400f } } };
            var vAfterAssim = BuildBaseEra1View();
            vAfterAssim.Economy.InfluenceStock = 172.6f;
            vAfterAssim.Diplomacy.KnownMinorFactions = new();
            vAfterAssim.Settlements.Add(new() { MainTerritoryIndex = 819, Status = "City" });
            var (assimOk, assimMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionType = "minor_treaty", Parameters = new() { ["minorEmpireIndex"] = "5", ["treaty"] = "Assimilate" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                vBeforeAssim, vAfterAssim);
            Assert(assimOk &&
                   assimMsg.Contains("Quoted=`400` Inf") && assimMsg.Contains("Influence=572.6 -> 172.6") &&
                   assimMsg.Contains("all active Money/Influence patronage streams ended automatically"),
                $"FB#58 + T40 E0 minor_treaty Assimilate diff must echo Paid Inf and auto-ended patronage streams. Got: {assimMsg}");
        });

        Run("188. Patrol #105 (FB#59-#60): Minor L3 Assimilate Pre-Flight & Failure Diagnostics with Exact Influence Cost, and Per-Empire Incoming Demand Alert + Grievance Gain/Holder Clarity", () =>
        {
            // (a) FB#59: minor_treaty(Assimilate) pre-flight & FormatMinorFailureEcho surface exact L3 Assimilate cost (1114 Inf) & NotEnoughInfluence (never just the first 4 L1 treaties)!
            var v59 = BuildBaseEra1View();
            v59.Economy.InfluenceStock = 468.0f;
            v59.Diplomacy.KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new()
                {
                    MinorEmpireIndex = 4, Name = "Nok", Status = "Zenith",
                    MyPatronageStock = 100f, TotalPatronage = 142f, MyPatronageShare = 0.704f,
                    PatronageLevelApplied = 3, CurrentPermission = "AllowInvestment", PatronizeFailures = "None",
                    EnactTreatyFailures = new()
                    {
                        "OpenContact=None", "TradingCharter=None", "MercenaryCharter=None", "ScienceCollaboration=None",
                        "ProfitSharing=NotEnoughInfluence", "PrivilegedContract=NotEnoughInfluence", "CulturalExchange=NotEnoughInfluence",
                        "Puppet=NotEnoughInfluence", "Assimilate=NotEnoughInfluence"
                    },
                    EnactTreatyCosts = new() { 139f, 279f, 279f, 279f, 557f, 557f, 557f, 1114f, 1114f }
                }
            };
            v59.Diplomacy.MinorTreatyNames=v59.Diplomacy.KnownMinorFactions.Single()
                .EnactTreatyFailures.Select(row=>row.Split('=')[0]).ToList();
            string? assimPreErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "minor_treaty",
                Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "4", ["treaty"] = "Assimilate" }
            }, v59);
            Assert(assimPreErr != null &&
                   assimPreErr.Contains("ERROR [InsufficientInfluence]") &&
                   assimPreErr.Contains("`1114` Influence") &&
                   assimPreErr.Contains("InfluenceStock=468.0") &&
                   assimPreErr.Contains("NotEnoughInfluence"),
                $"FB#59 minor_treaty Assimilate pre-flight must return InsufficientInfluence with exact 1114 Inf cost. Got: {assimPreErr}");

            string minorEcho = SimulationOrderToolHandler.FormatMinorFailureEcho("minor_treaty", new Dictionary<string, string> { ["minorEmpireIndex"] = "4", ["treaty"] = "Assimilate" }, v59);
            Assert(minorEcho.Contains("RequestedTreaty=Assimilate(cost=1114 Inf, flags=NotEnoughInfluence)") &&
                   minorEcho.Contains("YourInfluenceStock=468.0 Inf") &&
                   !minorEcho.Contains("TreatyFailures=[OpenContact=None"),
                $"FB#59 FormatMinorFailureEcho must surface RequestedTreaty=Assimilate with cost & flags instead of first 4 L1 treaties. Got: {minorEcho}");

            // (b) FB#60: Diplomacy panel & [L2.9] distinguish viewer's own Aggrieved=E3 ForceCivic grievance from Maya's incoming demand (AcceptDemands/RefuseDemands/StallForTime),
            // AND render concrete incoming demand terms whenever Bridge populates them!
            var v60 = BuildBaseEra1View();
            v60.Meta.EmpireIndex = 3;
            v60.Diplomacy.Grievances = new List<GrievanceDto>
            {
                new()
                {
                    Index = 0, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 2,
                    GrievanceType = "DiscardedCivicsShakedown", Status = "Active",
                    TargetTerritoryIndex = -1, TargetGainType = "ForceCivic", TargetGainParamName = "Civics_Government01", RemainingTurns = 0
                }
            };
            v60.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Maya", OtherFactionName = "Civilization_Era2_MayaCivilization",
                    OtherEraIndex = 2, DiplomaticState = "Peace", TurnWhenStateBegun = 13, ActiveAgreements = "NonAggression",
                    AvailableActions = new()
                    {
                        new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, MyWarSupportGain = 30f, OtherWarSupportGain = 0f, DestinationState = "Peace" },
                        new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, MyWarSupportGain = 0f, OtherWarSupportGain = 10f, DestinationState = "Peace" },
                        new() { Action = "StallForTime", IsAvailable = true, CanAfford = true, MyWarSupportGain = 0f, OtherWarSupportGain = 0f, DestinationState = "Peace" }
                    }
                }
            };
            string dipV063 = EnginePanelInspector.InspectPanel(v60, "diplomacy", null);
            Assert(dipV063.Contains("[INCOMING DEMAND ACTIVE from Empire #2]") &&
                   dipV063.Contains("`AcceptDemands` immediately surrenders ALL of Empire #2's demanded terms") &&
                   dipV063.Contains("HeldBy=YOU(E3) against E2") &&
                   dipV063.Contains("Gain=`ForceCivic`") &&
                   dipV063.Contains("Civics_Government01"),
                $"FB#60 diplomacy panel must surface incoming demand rules alert (v0.6.3 fallback) and full Grievance holder/gain terms. Got:\n{dipV063}");

            // Once incoming Demands ARE present in DTO (v0.6.4+), render concrete incoming demand terms directly on Empire #2's block!
            v60.Diplomacy.Demands = new List<DemandDto>
            {
                new() { Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = 3, GrievanceType = "OppressingTheFaithful", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 45, TurnCreated = 41 }
            };
            string dipV064 = EnginePanelInspector.InspectPanel(v60, "diplomacy", null);
            Assert(dipV064.Contains("[INCOMING DEMAND from Empire #2]") &&
                   dipV064.Contains("OppressingTheFaithful") &&
                   dipV064.Contains("Terr=#45") &&
                   !dipV064.Contains("Bridge v0.6.3 snapshot only extracts outbound"),
                $"FB#60 diplomacy panel must render exact incoming Demand terms when populated in DTO. Got:\n{dipV064}");
        });

        Run("189. Patrol #106 (FB#62): Merchant Power Investor Honest Bridge v0.6.3 DepositIndex Diagnostic vs Clean Auto-Mount When ResourceDepositIndex >= 0", () =>
        {
            var v62 = BuildBaseEra1View();
            v62.Meta.WorldWidth = 76; v62.Meta.WorldHeight = 40;
            v62.EraAndCulture.CurrentEraIndex = 2;
            v62.EraAndCulture.CurrentFactionName = "Civilization_Era2_Carthage";
            v62.EraAndCulture.AffinityOrientation = "Merchant";
            v62.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Merchant",
                ["Ability"] = "merchant_power_investor (Power Investor)",
                ["CooldownTurns"] = "0",
                ["CooldownDuration"] = "5",
                ["InfluenceCost"] = "10",
                ["FailureFlags"] = "None"
            };
            v62.Economy.InfluenceStock = 618f;
            v62.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic03", LocalizedName = "Iron", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = true },
                new() { Name = "Luxury29", LocalizedName = "Mercury", IsStrategic = false, HasAppeared = true, IsExtractionUnlocked = true }
            };
            v62.Settlements[0].SettlementGuid = 1701UL;
            v62.Settlements[0].Name = "Kiš";
            v62.Settlements[0].Status = "City";
            v62.Settlements[0].MainTerritoryIndex = 9;
            v62.Settlements[0].AttachedTerritoryIndices = new() { 9 };
            v62.Map.ExploredTerritories = new() { new() { TerritoryIndex = 9, OwnerEmpireIndex = 0, SettlementStatus = "City" } };
            // Case 1 (Bridge v0.6.3): revealed POI_ResourceDeposit* exists, but ResourceDepositIndex == -1 and ExploredResourceDeposits is empty!
            v62.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 24 * 76 + 30, Column = 30, Row = 24, TerritoryIndex = 9, PoiName = "POI_ResourceDeposit03", ResourceDepositIndex = -1 },
                new() { TileIndex = 25 * 76 + 29, Column = 29, Row = 25, TerritoryIndex = 9, PoiName = "POI_ResourceDeposit29", ResourceDepositIndex = -1 }
            };
            var (availV063, reasonV063) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", v62);
            Assert(!availV063 && reasonV063.StartsWith("BridgeV063DepositIndexUnavailable", StringComparison.Ordinal),
                $"FB#62 Merchant Power Investor must stay safely unmounted on Bridge v0.6.3 with BridgeV063DepositIndexUnavailable (not NoRevealedEligibleDepositForPowerInvestor). Got: avail={availV063}, reason={reasonV063}");
            var (devAvailV063, devReasonV063) = ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", v62);
            Assert(!devAvailV063 && devReasonV063.StartsWith("BridgeV063DepositIndexUnavailable", StringComparison.Ordinal),
                $"FB#62 Merchant develop_deposit must also report BridgeV063DepositIndexUnavailable. Got: avail={devAvailV063}, reason={devReasonV063}");

            var (promptV063, _) = TurnPromptAssembler.Assemble(v62, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            Assert(promptV063.Contains("intentionally unmounted on Bridge v0.6.3") &&
                   promptV063.Contains("ResourceDepositIndex=-1"),
                "FB#62 [L2.3] prompt must honestly explain Bridge v0.6.3 DepositIndex omission for Merchant Power Investor.");

            string? depMissingErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "invest_resource_deposit",
                Parameters = new Dictionary<string, string> { ["tileIndex"] = (24 * 76 + 30).ToString() }
            }, v62);
            Assert(depMissingErr != null && depMissingErr.Contains("ERROR [DepositIndexUnavailableOnBridgeV063]"),
                $"FB#62 invest_resource_deposit without depositIndex must return clean DepositIndexUnavailableOnBridgeV063. Got: {depMissingErr}");

            // Case 2 (Bridge v0.6.4+): once ResourceDepositIndex >= 0 is populated on the hex, use_affinity mounts immediately!
            v62.Map.ExploredHexTiles[0].ResourceDepositIndex = 12;
            var (availV064, reasonV064) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", v62);
            Assert(availV064 && reasonV064 == "MerchantPowerInvestorDepositReady",
                $"FB#62 Merchant Power Investor must auto-mount immediately once ResourceDepositIndex >= 0 is present. Got: avail={availV064}, reason={reasonV064}");
        });

        Run("190. Patrol #107 (FB#63-#68): Zero-Restart FoW-Safe IncomingDemandProjector, Built Wonder Progress Suppression, OnGoingCrisis Trade Lock Clarity, Road=None Live ForecastUpkeep & Nearest-First map_pins(frontiers) Filtering/Pagination", () =>
        {
            // (a) FB#66/#67: IncomingDemandProjector projects ONLY formally delivered DemandDtos to exact recipient,
            // NEVER copies Grievances or 3rd-party demands, deduplicates on re-sync, and evicts once resolved!
            var vE0 = BuildBaseEra1View();
            vE0.Meta.EmpireIndex = 0;
            vE0.Meta.BridgeVersion = "0.6.3";
            vE0.Meta.GameId = "legacy-demand";
            vE0.Meta.Turn = 45;
            vE0.Diplomacy.Demands = new()
            {
                new() { Index = 0, InitiatorEmpireIndex = 0, TargetEmpireIndex = 1, GrievanceType = "OppressingTheFaithful", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 39, TurnCreated = 45 },
                new() { Index = 1, InitiatorEmpireIndex = 0, TargetEmpireIndex = 2, GrievanceType = "BrokenPromise", Status = "Valid", TargetGainType = "Money", MoneyValue = 250f, TurnCreated = 45 }
            };
            vE0.Diplomacy.Grievances = new()
            {
                new() { Index = 9, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, GrievanceType = "PrivateUndemandedGrievance", Status = "Valid", TargetGainType = "Money", MoneyValue = 500f, RemainingTurns = 10 }
            };

            var vE1 = BuildBaseEra1View();
            vE1.Meta.EmpireIndex = 1;
            vE1.Meta.BridgeVersion = vE0.Meta.BridgeVersion;
            vE1.Meta.GameId = vE0.Meta.GameId;
            vE1.Meta.Turn = vE0.Meta.Turn;
            vE1.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 39, Name = "Qadesh", OwnerEmpireIndex = 1 });
            vE1.Diplomacy.Demands = new(); // Bridge v0.6.3 omits incoming demands
            vE1.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", OtherFactionName = "Civilization_Era1_OlmecCivilization",
                    OtherEraIndex = 1, DiplomaticState = "Peace",
                    AvailableActions = new()
                    {
                        new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "StallForTime", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                    }
                }
            };

            var projector = new IncomingDemandProjector();
            int inj1 = projector.SyncAndProjectAll(new Dictionary<int, EmpireCompleteHumanView> { [0] = vE0, [1] = vE1 });
            Assert(inj1 == 1 && vE1.Diplomacy.Demands.Count == 1 &&
                   vE1.Diplomacy.Demands[0].InitiatorEmpireIndex == 0 &&
                   vE1.Diplomacy.Demands[0].TargetTerritoryIndex == 39,
                $"FB#66/#67 must project ONLY E0->E1 formal Demand (not E0->E2, not private Grievance). inj={inj1}, count={vE1.Diplomacy.Demands.Count}");
            // Deduplication check (Bridge v0.6.4 forward compatibility)
            int injDup = projector.SyncAndProjectAll(new Dictionary<int, EmpireCompleteHumanView> { [0] = vE0, [1] = vE1 });
            Assert(injDup == 0 && vE1.Diplomacy.Demands.Count == 1, $"FB#66/#67 must deduplicate identical demands on re-sync. injDup={injDup}");

            string e1DipPanel = EnginePanelInspector.InspectPanel(vE1, "diplomacy", null);
            Assert(e1DipPanel.Contains("[INCOMING DEMAND from Empire #0]") &&
                   e1DipPanel.Contains("OppressingTheFaithful") &&
                   e1DipPanel.Contains("Gain=`Territory`, Terr=#39 \"Qadesh\"") &&
                   e1DipPanel.Contains("Created=T45") &&
                   !e1DipPanel.Contains("Bridge v0.6.3 snapshot only extracts outbound demands") &&
                   !e1DipPanel.Contains("PrivateUndemandedGrievance") &&
                   !e1DipPanel.Contains("BrokenPromise"),
                $"FB#66/#67 diplomacy panel must enumerate exact incoming demand terms without leaking grievances or 3rd-party demands. Got:\n{e1DipPanel}");

            var (e1Prompt, _) = TurnPromptAssembler.Assemble(vE1, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            Assert(e1Prompt.Contains("[INCOMING DEMAND from Empire #0]") && e1Prompt.Contains("Terr=#39 \"Qadesh\""),
                "FB#66/#67 [L2.9] prompt must display projected incoming demand terms with explored territory name.");

            // Mid-turn resolution eviction: once E1 accepts/refuses (AcceptDemands/RefuseDemands/StallForTime all IsAvailable=false),
            // stale cached demands must NOT be re-injected!
            var vE1PostRefuse = BuildBaseEra1View();
            vE1PostRefuse.Meta.EmpireIndex = 1;
            vE1PostRefuse.Meta.BridgeVersion = vE0.Meta.BridgeVersion;
            vE1PostRefuse.Meta.GameId = vE0.Meta.GameId;
            vE1PostRefuse.Meta.Turn = vE0.Meta.Turn;
            vE1PostRefuse.Diplomacy.Demands = new();
            vE1PostRefuse.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 0, DiplomaticState = "Peace",
                    AvailableActions = new()
                    {
                        new() { Action = "AcceptDemands", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                        new() { Action = "RefuseDemands", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                        new() { Action = "StallForTime", IsAvailable = false, FailureFlags = "OtherHasNoDemand" }
                    }
                }
            };
            int injPost = projector.InjectIncomingDemands(1, vE1PostRefuse);
            Assert(injPost == 0 && vE1PostRefuse.Diplomacy.Demands.Count == 0,
                $"FB#66/#67 resolved incoming demand must be evicted and never re-injected. injPost={injPost}");

            // (b) FB#64: Built wonder (Stonehenge) must NEVER display inherited EWC Progress/Remaining/Settlement/UnclaimBlocked
            // in view_panel(wonders), [L2.8] prompt, or map_pins(wonders), while active InConstruction Mausoleum keeps them!
            var v64 = BuildBaseEra1View();
            v64.Meta.BridgeVersion = "0.6.3";
            v64.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 14 * 76 + 18, Column = 18, Row = 14, TerritoryIndex = 10, VisibilityState = "LiveVisible" },
                new() { TileIndex = 9 * 76 + 12, Column = 12, Row = 9, TerritoryIndex = 11, VisibilityState = "LiveVisible" }
            };
            var builtStonehenge = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_Stonehenge", LocalizedName = "Stonehenge",
                EraIndex = 1, Status = "Built", IsBuilt = true, IsClaimedByViewer = true, ClaimedByEmpireIndex = 0,
                BuiltTileIndex = 14 * 76 + 18, Column = 18, Row = 14, FameOnFirstCompletion = 100f, FameSource = "FirstOwnerAddFame",
                EngineProductionCost = 1400f, ProductionCostSource = "L1Ewc", IsEngineProductionCostExact = true,
                // Simulated Bridge v0.6.3 reused-EWC-slot leak:
                IsInConstruction = true, ProgressPercent = 36, RemainingTurns = 14,
                PlacementSettlementGuid = 901UL, PlacementSettlementName = "San Lorenzo",
                UnclaimFailureFlags = "ArtificialWonderTooLateToUnclaim"
            };
            var activeMausoleum = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_MausoleumAtHalicarnassus", LocalizedName = "Mausoleum at Halicarnassus",
                EraIndex = 2, Status = "InConstruction", IsBuilt = false, IsClaimedByViewer = true, ClaimedByEmpireIndex = 0,
                BuiltTileIndex = 9 * 76 + 12, Column = 12, Row = 9, FameOnFirstCompletion = 100f, FameSource = "FirstOwnerAddFame",
                EngineProductionCost = 1400f, ProductionCostSource = "L1Ewc", IsEngineProductionCostExact = true,
                IsInConstruction = true, ProgressPercent = 36, RemainingTurns = 14,
                PlacementSettlementGuid = 999UL, PlacementSettlementName = "La Venta"
            };
            v64.WondersAndProjects.ArtificialWonders = new() { builtStonehenge, activeMausoleum };

            Assert(EnginePanelInspector.FormatWonderProgressTag(v64, builtStonehenge).Length == 0 &&
                   EnginePanelInspector.FormatWonderClaimDiagnosticsTag(v64, builtStonehenge).Length == 0,
                "FB#64 Built wonder must suppress Progress and ClaimDiagnostics.");
            var (l28Prompt64, _) = TurnPromptAssembler.Assemble(v64, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            string stoneL28 = l28Prompt64.Split('\n').FirstOrDefault(l => l.Contains("Stonehenge") && l.Contains("CLAIMED BY YOU")) ?? string.Empty;
            string mausL28 = l28Prompt64.Split('\n').FirstOrDefault(l => l.Contains("Mausoleum") && l.Contains("CLAIMED BY YOU")) ?? string.Empty;
            Assert(!string.IsNullOrEmpty(stoneL28) && !stoneL28.Contains("Progress=") && !stoneL28.Contains("San Lorenzo") &&
                   mausL28.Contains("Progress=`36%`") && mausL28.Contains("La Venta"),
                $"FB#64 [L2.8] prompt must suppress progress on Built Stonehenge while preserving active Mausoleum.\nStoneL28: {stoneL28}\nMausL28: {mausL28}");
            string wPanel64 = EnginePanelInspector.InspectPanel(v64, "wonders", null);
            string stoneLine = wPanel64.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("- Stonehenge", StringComparison.Ordinal)) ?? string.Empty;
            string mausLine = wPanel64.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("- Mausoleum", StringComparison.Ordinal)) ?? string.Empty;
            Assert(!string.IsNullOrEmpty(stoneLine) && !stoneLine.Contains("Progress=") && !stoneLine.Contains("San Lorenzo") && !stoneLine.Contains("Remaining=") && !stoneLine.Contains("CostSource=`L1Ewc`") &&
                   mausLine.Contains("Progress=`36%`") && mausLine.Contains("La Venta"),
                $"FB#64 view_panel(wonders) must suppress progress & stale L1Ewc cost on Built Stonehenge while preserving active Mausoleum.\nStonehenge: {stoneLine}\nMausoleum: {mausLine}");
            string wPins64 = LiveMapDatabase.ExecuteMapPins(v64, "wonders", null);
            string stonePin = wPins64.Split('\n').FirstOrDefault(l => l.Contains("Stonehenge")) ?? string.Empty;
            string mausPin = wPins64.Split('\n').FirstOrDefault(l => l.Contains("Mausoleum")) ?? string.Empty;
            Assert(!stonePin.Contains("Progress=") && !stonePin.Contains("San Lorenzo") &&
                   mausPin.Contains("Progress=`36%`") && mausPin.Contains("La Venta"),
                $"FB#64 map_pins(wonders) must suppress progress on Built Stonehenge while preserving active Mausoleum.\nStonePin: {stonePin}\nMausPin: {mausPin}");

            // (c) FB#65 + FB#68: OnGoingCrisis trade lock clarity & CanBuyNow/CanCancelNow + Road=None valid live ForecastUpkeep
            var vTrade = BuildBaseEra1View();
            vTrade.Meta.EmpireIndex = 3;
            vTrade.Diplomacy.MajorRelations = new()
            {
                // FB#68: Road=None with valid LuxuryTrade + exact engine IncreaseResourceUpkeep=38.08
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", OtherFactionName = "Civilization_Era1_OlmecCivilization",
                    DiplomaticState = "Peace", ActiveAgreements = "LuxuryTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        TradeFailureFlags = "None", RoadStatus = "None",
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = false,
                        CurrentUpkeep = 0f, UpkeepPreview = 95.2f, IncreaseResourceUpkeep = 38.08f,
                        BuyAllLuxuriesUpkeep = 231.907f, BuyAllStrategicsUpkeep = 117.952f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", IsStrategic = false, AvailableCount = 2, PurchasedCount = 0, AffordableCount = 2, MoneyCost = 15f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" }
                        }
                    }
                },
                // FB#65: Active road under OnGoingCrisis, with no license receipt
                new()
                {
                    OtherEmpireIndex = 1, OtherEmpireName = "Carthage", OtherFactionName = "Civilization_Era2_Carthage",
                    DiplomaticState = "Peace", ActiveAgreements = "AllResourceTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        TradeFailureFlags = "OnGoingCrisis", RoadStatus = "Active",
                        IsLuxuryTradeAllowed = false, IsStrategicTradeAllowed = false,
                        CurrentUpkeep = 25.92f, IncreaseResourceUpkeep = 35.078f, DecreaseResourceUpkeep = 17.841f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource26", ResourceName = "Luxury26", LocalizedName = "Ambergris", IsStrategic = false, AvailableCount = 3, PurchasedCount = 3, AffordableCount = 0, MoneyCost = 25f, IncreaseTradeFailures = "OnGoingCrisis", DecreaseTradeFailures = "OnGoingCrisis" }
                        }
                    }
                }
            };
            Assert(!EnginePanelInspector.IsTradeLinkDisabled(vTrade.Diplomacy.MajorRelations[0].ExternalTrade),
                "FB#68 Road=None with LuxuryAllowed=True must NOT be treated as a disabled trade link!");
            string tradePanel = EnginePanelInspector.InspectPanel(vTrade, "diplomacy", "0") + "\n" +
                                EnginePanelInspector.InspectPanel(vTrade, "diplomacy", "1");
            Assert(tradePanel.Contains("CanBuyNow=`True`, CanCancelNow=`False`") &&
                   tradePanel.Contains("NextNewTypeLinkUpkeep=`-38.1/t`") &&
                   tradePanel.Contains("BuyAllUpkeep=`-231.9/t`") &&
                   tradePanel.Contains("opening your 1st route with this partner establishes a new trade link") &&
                   tradePanel.Contains("ForecastLinkUpkeep=`-38.1/t`") &&
                   tradePanel.Contains("CanBuyNow=`False`, CanCancelNow=`False`") &&
                   tradePanel.Contains("Trade Crisis Lock (`OnGoingCrisis`)") &&
                   tradePanel.Contains("Read delivery and link upkeep separately") &&
                   !tradePanel.Contains("continue delivering"),
                $"FB#65/#68 diplomacy panel must show live Road=None upkeep forecast AND OnGoingCrisis CanBuyNow/CanCancelNow lock explanation. Got:\n{tradePanel}");

            string? crisisCancelErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "trade_resource",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["resourceType"] = "Resource26", ["count"] = "0" }
            }, vTrade);
            Assert(crisisCancelErr != null && crisisCancelErr.Contains("ERROR [TradeCancelBlocked]") && crisisCancelErr.Contains("OnGoingCrisis"),
                $"FB#65 cancelling license under OnGoingCrisis must return clean TradeCancelBlocked error. Got: {crisisCancelErr}");

            // (d) FB#63: map_pins(type="frontiers") sorts strictly nearest-first across terrain classes and supports terrainClass/territoryId/limit/offset!
            var v63 = BuildBaseEra1View();
            v63.Meta.WorldWidth = 76;
            v63.Meta.WorldHeight = 43;
            v63.Military.OwnArmies = new()
            {
                new() { ArmyGuid = 703UL, Column = 53, Row = 21, TileIndex = 21 * 76 + 53, CanMoveOnWater = true, CanLostAtSea = true }
            };
            v63.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 3 * 76 + 9, Column = 9, Row = 3, TerritoryIndex = 3, TerrainType = "TerrainType_WoodLand", IsWater = false, MovementType = "Ground", NodeFlags = "Stoppable" },
                new() { TileIndex = 29 * 76 + 53, Column = 53, Row = 29, TerritoryIndex = 40, TerrainType = "TerrainType_CoastalWater", IsWater = true, MovementType = "ShallowWater", NodeFlags = "Stoppable" },
                new() { TileIndex = 30 * 76 + 53, Column = 53, Row = 30, TerritoryIndex = 40, TerrainType = "TerrainType_CoastalWater", IsWater = true, MovementType = "ShallowWater", NodeFlags = "Stoppable" }
            };
            string fAll = LiveMapDatabase.ExecuteMapPins(v63, "frontiers", 703UL);
            int idxNear = fAll.IndexOf("(53,29)", StringComparison.Ordinal);
            int idxFar = fAll.IndexOf("(9,3)", StringComparison.Ordinal);
            Assert(idxNear > 0 && idxFar > idxNear && fAll.Contains("sorted nearest-first from Army 703"),
                $"FB#63 map_pins(frontiers) must sort nearest gateway (53,29) BEFORE far gateway (9,3). Got:\n{fAll}");
            string fLandOnly = LiveMapDatabase.ExecuteMapPins(v63, "frontiers", 703UL, terrainClass: "land");
            Assert(fLandOnly.Contains("(9,3)") && !fLandOnly.Contains("(53,29)"),
                $"FB#63 terrainClass=land filter must return only land frontiers. Got:\n{fLandOnly}");
            string fPaged = LiveMapDatabase.ExecuteMapPins(v63, "frontiers", 703UL, limit: 1, offset: 1, territoryId: 40);
            Assert(fPaged.Contains("(53,30)") && !fPaged.Contains("(53,29)") && !fPaged.Contains("(9,3)"),
                $"FB#63 territoryId=40 + limit=1 + offset=1 must return the 2nd nearest Terr#40 frontier (53,30). Got:\n{fPaged}");
        });

        Run("191. Patrol #108 (FB#69-#71): [L2.3] Top-Bar Money/Influence Stock Immune to Era-Transition Compaction, Grievance Locked-At-War IL Parity & Simultaneous Mid-Turn War/Ransack Alert", () =>
        {
            // (a) FB#70: Even with Era Transition unlocked (many verbose Next-Era Cultures + Legacy Traits + Era Stars
            // triggering MaxL23Chars compaction), Macro Yields & Stocks (MoneyStock/InfluenceStock) MUST stay visible!
            var v70 = BuildBaseEra1View();
            v70.Economy.MoneyStock = 407.8f;
            v70.Economy.MoneyNet = 42.5f;
            v70.Economy.InfluenceStock = 1776.5f;
            v70.Economy.InfluenceNet = 85.0f;
            v70.EraAndCulture.IsNextEraUnlocked = true;
            v70.EraAndCulture.HasChosenNextFaction = false;
            v70.EraAndCulture.LegacyTraitNames = new()
            {
                "LegacyTrait_Era0_DefaultTribe", "LegacyTrait_Era0_Money", "LegacyTrait_Era1_OlmecCivilization",
                "LegacyTrait_Era1_Upgrade", "LegacyTrait_Era1_Upgrade_Cultural"
            };
            v70.EraAndCulture.NextEraCultureOptions = Enumerable.Range(1, 8).Select(i => new NextCultureOptionDto
            {
                FactionName = $"Civilization_Era3_Culture{i}",
                LocalizedName = $"Culture {i}",
                Orientation = "Builder",
                IsAvailable = true,
                LegacyTraitName = $"LegacyTrait_Era3_Culture{i}",
                LegacyTraitEffects = new() { new string('X', 260) }
            }).ToList();
            var (prompt70, _) = TurnPromptAssembler.Assemble(v70, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            int idxMacro = prompt70.IndexOf("- **Macro Yields & Stocks**:", StringComparison.Ordinal);
            int idxEraOpts = prompt70.IndexOf("ERA TRANSITION UNLOCKED", StringComparison.Ordinal);
            Assert(idxMacro > 0 && prompt70.Contains("Money=`407.8`") && prompt70.Contains("Influence=`1776.5`") &&
                   prompt70.Contains("Cities & City Cap Parameters") && (idxEraOpts < 0 || idxMacro < idxEraOpts),
                $"FB#70 [L2.3] Macro Yields & Stocks must appear ABOVE Era-Transition roster and NEVER be clipped by MaxL23Chars. idxMacro={idxMacro}, idxEraOpts={idxEraOpts}");

            // (b) FB#71: HUMANKIND DiplomaticState_War.IsAvailable(DiplomaticGrievanceAction) == false -> WrongDiplomaticAction!
            var v71 = BuildBaseEra1View();
            v71.Meta.EmpireIndex = 3;
            v71.Meta.Turn = 50;
            v71.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 2, OtherEmpireName = "Maya", OtherEraIndex = 2, DiplomaticState = "War", IsAtWar = true }
            };
            v71.Diplomacy.Grievances = new()
            {
                new() { Index = 0, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 2, GrievanceType = "DiscardedCivicsShakedown", Status = "Active", TargetGainType = "ForceCivic", TargetGainParamName = "Civics_Government01", RemainingTurns = 0 }
            };
            var (gAvailWar, gReasonWar) = ActionAvailabilityEvaluator.EvaluateToolAvailability("grievance", v71);
            Assert(!gAvailWar && gReasonWar == "AllOwnGrievancesLocked(GrievanceLockedAtWar)",
                $"FB#71 grievance tool must unmount when all own Active grievances target War enemies. Got avail={gAvailWar}, reason={gReasonWar}");

            string? gWarErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "grievance_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["grievanceIndex"] = "0", ["action"] = "RenounceGrievance" }
            }, v71);
            Assert(gWarErr != null && gWarErr.Contains("ERROR [GrievanceLockedAtWar]") && gWarErr.Contains("DiplomaticState_War"),
                $"FB#71 grievance_action at War must return GrievanceLockedAtWar. Got: {gWarErr}");

            string dip71 = EnginePanelInspector.InspectPanel(v71, "diplomacy", null);
            Assert(dip71.Contains("LOCKED: `GrievanceLockedAtWar`"), $"FB#71 diplomacy panel must mark War-locked grievance inline. Got:\n{dip71}");
            var (p71, _) = TurnPromptAssembler.Assemble(v71, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null, null, 0);
            Assert(p71.Contains("LOCKED=`GrievanceLockedAtWar`"), "FB#71 [L2.9] prompt must mark War-locked grievance inline.");

            // Add a peaceful E0 with an Active grievance -> tool mounts again, E0 passes validation, E2 still blocked!
            v71.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", OtherEraIndex = 2, DiplomaticState = "Peace", IsAtWar = false });
            v71.Diplomacy.Grievances.Add(new() { Index = 1, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 0, GrievanceType = "BorderFriction", Status = "Active", TargetGainType = "Money", MoneyValue = 100f, RemainingTurns = 5 });
            var (gAvailMixed, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("grievance", v71);
            string? gPeaceErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "grievance_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["grievanceIndex"] = "1", ["action"] = "CreateDemand" }
            }, v71);
            Assert(gAvailMixed && gPeaceErr == null, $"FB#71 grievance against Peace partner must remain actionable. avail={gAvailMixed}, err={gPeaceErr}");

            // Bonus: trade_resource (trade_buy op="reduce", count=0) under OnGoingCrisis must return TradeCancelBlocked!
            v71.Diplomacy.MajorRelations[1].ExternalTrade = new TradePartnerStateDto
            {
                TradeFailureFlags = "OnGoingCrisis", RoadStatus = "Active", CurrentUpkeep = 25.9f,
                Offers = new() { new() { ResourceType = "Resource26", ResourceName = "Luxury26", LocalizedName = "Ambergris", PurchasedCount = 3, DecreaseTradeFailures = "OnGoingCrisis" } }
            };
            string? clearCrisisErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "trade_resource",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["resourceType"] = "Resource26", ["count"]="0" }
            }, v71);
            Assert(clearCrisisErr != null && clearCrisisErr.Contains("ERROR [TradeCancelBlocked]") && clearCrisisErr.Contains("OnGoingCrisis"),
                $"trade_resource under OnGoingCrisis must return TradeCancelBlocked. Got: {clearCrisisErr}");

            // (c) FB#69: Simultaneous mid-turn War + Ransack alert fires once with affected city Industry/Stability deltas!
            var v69Start = BuildBaseEra1View();
            v69Start.Meta.EmpireIndex = 3;
            v69Start.Meta.GameId="patrol-186"; v69Start.Meta.LoadId="held"; v69Start.Meta.Turn=49;
            v69Start.Meta.BridgeVersion="0.6.20"; v69Start.Meta.SandboxFrame=5;
            v69Start.Meta.SeatObservationSequence=1; v69Start.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(1);
            v69Start.Settlements = new()
            {
                new() { SettlementGuid = 818UL, Name = "Memphis", Status = "City", StabilityTarget = 81f, Yields = new FimsDto { Industry = 144.5f } },
                new() { SettlementGuid = 1009UL, Name = "Thebes", Status = "City", StabilityTarget = 46f, Yields = new FimsDto { Industry = 40.0f } }
            };
            v69Start.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 2, DiplomaticState = "Peace", IsAtWar = false }
            };
            var ctx69 = new ToolSessionContext(49, 3, new ArenaMatchConfig(), null!, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), null!);
            ctx69.SeedMidTurnAlertBaseline(v69Start);

            var v69MidTurn = BuildBaseEra1View();
            v69MidTurn.Meta.EmpireIndex = 3;
            v69MidTurn.Meta.GameId="patrol-186"; v69MidTurn.Meta.LoadId="held"; v69MidTurn.Meta.Turn=49;
            v69MidTurn.Meta.BridgeVersion="0.6.20"; v69MidTurn.Meta.SandboxFrame=10;
            v69MidTurn.Meta.SeatObservationSequence=2; v69MidTurn.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(2);
            v69MidTurn.Settlements = new()
            {
                new() { SettlementGuid = 818UL, Name = "Memphis", Status = "City", StabilityTarget = 81f, Yields = new FimsDto { Industry = 104.2f } },
                new() { SettlementGuid = 1009UL, Name = "Thebes", Status = "City", StabilityTarget = 36f, Yields = new FimsDto { Industry = 40.0f } }
            };
            v69MidTurn.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 2, DiplomaticState = "War", IsAtWar = true }
            };
            v69MidTurn.Military.ActiveRansacks = new()
            {
                new() { ArmyGuid = 1054UL, ArmyEmpireIndex = 2, TargetEmpireIndex = 3, Column = 41, Row = 32, TileIndex = 32 * 76 + 41, DistrictDefinitionName = "Extension_Era1_EgyptianKingdom", RemainingTurns = 3, InitialDuration = 3 }
            };
            string alert1 = ctx69.BuildSimultaneousMidTurnAlertIfChanged(v69MidTurn);
            string alert2 = ctx69.BuildSimultaneousMidTurnAlertIfChanged(v69MidTurn);
            Assert(alert1.Contains("[LIVE SIMULTANEOUS-TURN WAR ALERT]") &&
                   alert1.Contains("[LIVE SIMULTANEOUS-TURN RANSACK ALERT]") &&
                   alert1.Contains("144.5->104.2/t") &&
                   alert1.Contains("46%->36%") &&
                   string.IsNullOrEmpty(alert2),
                $"FB#69 mid-turn War + Ransack alert must fire once with affected city shifts and not repeat. alert1:\n{alert1}\nalert2:\n{alert2}");
        });

        Run("192. Patrol #109 (FB#72-#75): OpenBorder Foreign-District Move Diagnostic (No Bogus Closed-Borders Blame) & StatusDefinition DefaultDuration Exact Parity (Status_City_Learning05 5t vs Bridge 2t)", () =>
        {
            // (a) FB#73: When OpenBorder/Alliance is active with E1, move_army failure on E1's built District (26,10)
            // MUST replace Bridge v0.6.3's bogus '(closed borders block entry)' and surface the foreign district blocker!
            var v73 = BuildBaseEra1View();
            v73.Meta.EmpireIndex = 0;
            v73.Meta.WorldWidth = 76;
            v73.Military.OwnArmies = new()
            {
                new() { ArmyGuid = 1906UL, Column = 25, Row = 10, TileIndex = 10 * 76 + 25, TerritoryIndex = 38, MovementSpeed = 4f }
            };
            v73.Map.ExploredTerritories = new()
            {
                new() { TerritoryIndex = 38, Name = "Babylon", OwnerEmpireIndex = 1, SettlementStatus = "City" }
            };
            v73.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 10 * 76 + 25, Column = 25, Row = 10, TerritoryIndex = 38, TerrainType = "TerrainType_Forest", DistrictName = "" },
                new() { TileIndex = 10 * 76 + 26, Column = 26, Row = 10, TerritoryIndex = 38, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Base_Luxury" }
            };
            v73.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 1, DiplomaticState = "Peace", ActiveAgreements = "'NonAggression, AllResourceTrade, OpenBorder, ShareMaps'" }
            };
            var moveCmd = new GameActionCommandDto
            {
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1906", ["tileIndex"] = (10 * 76 + 26).ToString() }
            };
            const string rawBridgeErr = "Pathfinding failed to tileIndex=786 (status=Fail, steps=0): Territory #38 is already claimed by Empire #1 (closed borders block entry). Do not repeat tileIndex=786; pick another tile or toggle_auto_explore.";

            string openDiag = SimulationOrderToolHandler.EnhanceBridgeError(moveCmd, rawBridgeErr, v73);
            Assert(!openDiag.Contains("closed borders block entry") &&
                   !openDiag.Contains("sign `OpenBorders`") &&
                   openDiag.Contains("borders are NOT closed") &&
                   openDiag.Contains("Foreign District/City Tile Note") &&
                   openDiag.Contains("Extension_Base_Luxury"),
                $"FB#73 OpenBorder move failure onto foreign district must never blame closed borders and must name the district. Got:\n{openDiag}");

            v73.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged";
            string fogDiag = SimulationOrderToolHandler.EnhanceBridgeError(moveCmd, rawBridgeErr, v73);
            Assert(!fogDiag.Contains("Extension_Base_Luxury"), "Failure diagnostics must not identify a fogged foreign district.");
            // Closed borders (no OpenBorder/Alliance/War) MUST still report the closed-borders note!
            v73.Diplomacy.MajorRelations[0].ActiveAgreements = "'NonAggression'";
            string closedDiag = SimulationOrderToolHandler.EnhanceBridgeError(moveCmd, rawBridgeErr, v73);
            Assert(closedDiag.Contains("closed borders") && closedDiag.Contains("sign `OpenBorders`"),
                $"FB#73 closed-borders move failure must still explain closed borders. Got:\n{closedDiag}");

            // (b) FB#75: NarrativeEvent_Regular08 Status_City_Learning05 has ApplyStatus.Duration=-1 and
            // StatusDefinition.DefaultDuration=10 (IgnoreGameSpeed=False) -> at 0.5x Fast speed, engine applies 5t!
            bool resolved = OfficialEnglishLocalization.TryResolveStatusDuration(
                "NarrativeEvent_Regular08", "Status_City_Learning05",
                out int baseTurns, out bool ignoreSpeed, out bool forcedUnscaled);
            Assert(resolved && baseTurns == 10 && !ignoreSpeed && !forcedUnscaled,
                $"FB#75 Status_City_Learning05 must resolve DefaultDuration=10, IgnoreGameSpeed=False from mercurydatabases.assetbundle. Got resolved={resolved}, base={baseTurns}, ign={ignoreSpeed}, forced={forcedUnscaled}");

            string expanded = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "Status:Status_City_Learning05 for 2t", "NarrativeEvent_Regular08");
            Assert(expanded.Contains("for 10t [definition base, effective duration unknown]") &&
                   !expanded.Contains("for 2t") && !expanded.Contains("for 5t"),
                $"FB#75 Use the real definition base, never an old choice-expiry timer or a locally scaled value. {expanded}");

            string fallbackExpanded = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "Status:Status_Synthetic_Custom99 for 4t", "NarrativeEvent_Synthetic99");
            Assert(fallbackExpanded.Contains("for 4t [recorded text, effective duration unknown]") && !fallbackExpanded.Contains("for 2t"),
                $"FB#75 Preserve unknown status text with its provenance. {fallbackExpanded}");
        });

        Run("193. Patrol #110 (FB#76): EndWar White-Peace Terms Clarity Across Panel/[L2.9]/[L2.1]/Manual04 & Strict AvailableActions Filtering for CounterTreaty", () =>
        {
            var v76 = BuildBaseEra1View();
            v76.Meta.EmpireIndex = 3;
            v76.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Maya", OtherFactionName = "Civilization_Era2_MayaCivilization",
                    DiplomaticState = "War", IsAtWar = true,
                    PendingTreatyPropositions = new()
                    {
                        new() { TreatyType = "EndWar", PropositionStatus = "Proposed", InitiatorEmpireIndex = 2, SignerEmpireIndex = 3, TurnProposed = 53, Bribe = 0f }
                    },
                    AvailableActions = new()
                    {
                        new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "Peace" },
                        new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "War" },
                        new() { Action = "CounterTreaty", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction" }
                    }
                },
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Olmecs", OtherFactionName = "Civilization_Era1_OlmecCivilization",
                    DiplomaticState = "War", IsAtWar = true,
                    AvailableActions = new()
                    {
                        new() { Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true, InfluenceCost = 40f, FailureFlags = "None", DestinationState = "Peace" }
                    }
                },
                new()
                {
                    OtherEmpireIndex = 1, OtherEmpireName = "Carthage", OtherFactionName = "Civilization_Era2_Carthage",
                    DiplomaticState = "Peace", IsAtWar = false,
                    PendingTreatyPropositions = new()
                    {
                        new() { TreatyType = "Alliance", PropositionStatus = "Proposed", InitiatorEmpireIndex = 1, SignerEmpireIndex = 3, TurnProposed = 53, Bribe = 0f }
                    },
                    AvailableActions = new()
                    {
                        new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "CounterTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                    }
                }
            };

            string dip76 = EnginePanelInspector.InspectPanel(v76, "diplomacy", null);
            string e2EndWarLine = dip76.Split('\n').FirstOrDefault(l => l.Contains("Pending Treaty Proposition") && l.Contains("`EndWar`")) ?? string.Empty;
            string e1AlliLine = dip76.Split('\n').FirstOrDefault(l => l.Contains("Pending Treaty Proposition") && l.Contains("`Alliance`")) ?? string.Empty;
            Assert(e2EndWarLine.Contains("Terms=`WHITE PEACE ONLY`") &&
                   e2EndWarLine.Contains("0 territories ceded") &&
                   e2EndWarLine.Contains("liberates occupied cities") &&
                   e2EndWarLine.Contains("action=\"SignTreaty\" | \"IgnoreTreaty\"") &&
                   !e2EndWarLine.Contains("CounterTreaty"),
                $"FB#76 EndWar panel line must render exact White Peace terms and omit unavailable CounterTreaty. Got:\n{e2EndWarLine}");
            Assert(e1AlliLine.Contains("Mutual Defense & Military Access Alliance") &&
                   e1AlliLine.Contains("\"CounterTreaty\""),
                $"FB#76 Alliance panel line must keep CounterTreaty when AvailableActions permits it. Got:\n{e1AlliLine}");
            Assert(dip76.Contains("`ProposeEndWarTreaty`") && dip76.Contains("WHITE PEACE ONLY"),
                "FB#76 offeror ProposeEndWarTreaty option must also explicitly state WHITE PEACE ONLY.");

            var mand76 = MandatoryDecisionService.EvaluateAll(v76);
            var endWarLock = mand76.FirstOrDefault(m => m.Category == "DiplomaticProposal" && m.ReferenceId.StartsWith("2:Treaty:", StringComparison.Ordinal));
            Assert(endWarLock != null &&
                   endWarLock.ShortPromptLine.Contains("Incoming Treaty Proposal") &&
                   !endWarLock.ShortPromptLine.Contains("Countered Treaty Proposal") &&
                   endWarLock.ShortPromptLine.Contains("WHITE PEACE ONLY") &&
                   !endWarLock.ShortPromptLine.Contains("CounterTreaty"),
                $"FB#76 [L2.1] EndWar hard-lock must show Incoming Treaty Proposal + WHITE PEACE ONLY and never CounterTreaty. Got:\n{endWarLock?.ShortPromptLine}");

            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (p76, _) = TurnPromptAssembler.Assemble(v76, manuals, null, null, 0);
            string l29EndWar = p76.Split('\n').FirstOrDefault(l => l.Contains("[INCOMING TREATY PROPOSITION") && l.Contains("`EndWar`")) ?? string.Empty;
            Assert(l29EndWar.Contains("WHITE PEACE ONLY") && !l29EndWar.Contains("CounterTreaty"),
                $"FB#76 [L2.9] EndWar line must state WHITE PEACE ONLY and omit unavailable CounterTreaty. Got:\n{l29EndWar}");

            string ch04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(ch04.Contains("Strict White Peace") && ch04.Contains("EndWar` cannot be countered"),
                "FB#76 Manual 04 must document EndWar White Peace rules and non-counterability.");
        });
    }
}
