using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-16 Beta verification suite:
/// - Bug B9 CliHost readouts: merge_city Influence-currency quirk warning (only when multipliers diverge)
///   and buy_territory BoughtMyTerritory (10) grievance notice (never leaking seller treasury delta).
/// - CurrentRulesPanel.Sections.cs stays &lt;= 890L and cross-links B9 on MoneyInstantCostMultiplier.
/// - military:operations emits DLC6 inactive caveat when ExpansionActive != true (seat-isolated, fail-closed).
/// - military:air labels missile squadron home districts Silo= (and siloId= in patrol labels) while aircraft stay Airfield=,
///   keeps AirProduction line 603 unambiguous, and stays strictly &lt; 12,000 chars on a 10-city + 6-squadron fixture.
/// - Third-party Confirmation / LockedByBattle hints avoid circular phrasing and cite army_upkeep(op="reinforce"/"move_reinforce").
/// </summary>
public static class MR16MegacityPanelsAndUxPolishTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR16-Beta-1: B9 warning renders on merge_city Influence with diverging multipliers and buy_territory emits BoughtMyTerritory (10) notice", () =>
        {
            const string expectedB9 =
                "Native cost reflects GameSpeed MoneyInstantCostMultiplier (engine quirk B9) — do not estimate using InfluenceInstantCostMultiplier.";

            Assert(ExpansionQuote.MergeCityB9Warning == expectedB9,
                $"Unexpected B9 warning text: '{ExpansionQuote.MergeCityB9Warning}'.");
            Assert(ExpansionQuote.ShouldEmitMergeCityB9Warning("Influence", 0.7m, 1.0m) &&
                   ExpansionQuote.FormatMergeCityB9Warning("Influence", 0.7m, 1.0m) == expectedB9,
                "Influence currency with diverging multipliers must emit B9 warning.");
            Assert(!ExpansionQuote.ShouldEmitMergeCityB9Warning("Money", 0.7m, 1.0m) &&
                   ExpansionQuote.FormatMergeCityB9Warning("Money", 0.7m, 1.0m).Length == 0,
                "Money currency must omit B9 warning.");
            Assert(!ExpansionQuote.ShouldEmitMergeCityB9Warning("Influence", 1.0m, 1.0m) &&
                   ExpansionQuote.FormatMergeCityB9Warning("Influence", 1.0m, 1.0m).Length == 0,
                "Equal multipliers must omit B9 warning.");
            Assert(!ExpansionQuote.ShouldEmitMergeCityB9Warning("Influence", null, 1.0m) &&
                   !ExpansionQuote.ShouldEmitMergeCityB9Warning("Influence", 0.7m, null) &&
                   !ExpansionQuote.ShouldEmitMergeCityB9Warning(null, 0.7m, 1.0m) &&
                   !ExpansionQuote.ShouldEmitMergeCityB9Warning("", 0.7m, 1.0m),
                "Missing multipliers or currency must fail closed with no B9 warning.");

            var divergingRules = MakeSpeedRules(0.7m, 1.0m);
            var equalRules = MakeSpeedRules(1.0m, 1.0m);

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 400);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Memphis",
                Status = "City",
                MainTerritoryIndex = 1,
                AbsorbableCities = new List<MergeCityOptionDto>
                {
                    new() { TargetCityGuid = 1002UL, TargetCityName = "Thebes", CanMergeNow = true, CostExact = 450m, FailureFlags = "None" }
                },
                PurchasableTerritories = new List<BuyTerritoryOptionDto>
                {
                    new() { TerritoryIndex = 9, TargetEmpireIndex = 1, CanBuyNow = true, CostExact = 600m, FailureFlags = "None" }
                },
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new()
                    {
                        OperationName = "merge_city", ActionName = "MergeCityIntoCity",
                        AvailabilityKnown = true, CanDoNow = true, IsAvailable = true,
                        CurrencyType = "Influence", InfluenceCostExact = 450m
                    },
                    new()
                    {
                        OperationName = "buy_territory", ActionName = "BuyNeighbourSettlementWithMoney",
                        AvailabilityKnown = true, CanDoNow = true, IsAvailable = true,
                        CurrencyType = "Money", MoneyCostExact = 600m
                    }
                }
            };
            view.Settlements.Add(city);

            // AbsorbableCities path with diverging multipliers + Influence currency
            string actionsDiv = SettlementOperations.Read(view, new[] { city }, "actions", divergingRules);
            Assert(actionsDiv.Contains(expectedB9, StringComparison.Ordinal),
                $"SettlementOperations merge_city Influence with diverging multipliers must emit B9 warning:\n{actionsDiv}");
            Assert(actionsDiv.Contains("BoughtMyTerritory (10)", StringComparison.Ordinal) &&
                   !actionsDiv.Contains("treasury", StringComparison.OrdinalIgnoreCase) &&
                   !actionsDiv.Contains("delta", StringComparison.OrdinalIgnoreCase),
                $"buy_territory preview must emit BoughtMyTerritory (10) grievance notice without seller treasury delta:\n{actionsDiv}");

            // Equal multipliers -> omitted
            string actionsEq = SettlementOperations.Read(view, new[] { city }, "actions", equalRules);
            Assert(!actionsEq.Contains("quirk B9", StringComparison.Ordinal),
                $"Equal multipliers must omit B9 warning:\n{actionsEq}");

            // Money currency -> omitted
            city.SettlementActionSummaries[0].CurrencyType = "Money";
            string actionsMoney = SettlementOperations.Read(view, new[] { city }, "actions", divergingRules);
            Assert(!actionsMoney.Contains("quirk B9", StringComparison.Ordinal),
                $"Money currency must omit B9 warning:\n{actionsMoney}");

            // Non-absorbable fallback summary row path with Influence + diverging multipliers
            city.AbsorbableCities.Clear();
            city.SettlementActionSummaries[0].CurrencyType = "Influence";
            city.SettlementActionSummaries[0].CanDoNow = false;
            city.SettlementActionSummaries[0].FailureFlags = "NoValidTarget";
            string actionsSummary = SettlementOperations.Read(view, new[] { city }, "actions", divergingRules);
            Assert(actionsSummary.Contains(expectedB9, StringComparison.Ordinal),
                $"merge_city summary row with Influence and diverging multipliers must emit B9 warning:\n{actionsSummary}");

            // ActionLocked buy_territory omits grievance notice on locked row; eligible cities panel includes it.
            city.SettlementActionSummaries[1].CanDoNow = false;
            city.SettlementActionSummaries[1].FailureFlags = "ActionLocked";
            string actionsLockedBuy = SettlementOperations.Read(view, new[] { city }, "actions", divergingRules);
            Assert(!actionsLockedBuy.Contains("BoughtMyTerritory (10)", StringComparison.Ordinal),
                $"ActionLocked buy_territory row should not emit eligible-buy grievance notice:\n{actionsLockedBuy}");

            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            string buyCityLine = citiesPanel.Split('\n').Select(l => l.TrimEnd('\r'))
                .First(l => l.Contains("Adjacent Foreign Territories Eligible to Buy", StringComparison.Ordinal));
            Assert(buyCityLine.Contains("BoughtMyTerritory (10)", StringComparison.Ordinal) &&
                   !buyCityLine.Contains("treasury", StringComparison.OrdinalIgnoreCase) &&
                   !buyCityLine.Contains("delta", StringComparison.OrdinalIgnoreCase),
                $"cities panel buy_territory preview must emit BoughtMyTerritory (10) without seller treasury delta:\n{buyCityLine}");

            // Direct ExpansionQuote.Merge overload check
            city.AbsorbableCities.Add(new MergeCityOptionDto { TargetCityGuid = 1003UL, TargetCityName = "Luxor", CanMergeNow = true, CostExact = 300m });
            Assert(ExpansionQuote.Merge(city, "Influence", divergingRules).Contains(expectedB9, StringComparison.Ordinal) &&
                   !ExpansionQuote.Merge(city, "Money", divergingRules).Contains("quirk B9", StringComparison.Ordinal) &&
                   !ExpansionQuote.Merge(city, "Influence", equalRules).Contains("quirk B9", StringComparison.Ordinal),
                "ExpansionQuote.Merge overload must gate B9 warning strictly on Influence + diverging multipliers.");
        });

        run("MR16-Beta-2: CurrentRulesPanel.Sections.cs stays <= 890L and mentions B9 on MoneyInstantCostMultiplier", () =>
        {
            string repo = FindRepoRoot();
            string rulesPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            int lineCount = File.ReadAllLines(rulesPath).Length;
            Assert(lineCount <= 890, $"CurrentRulesPanel.Sections.cs must stay <= 890L, got {lineCount}L.");

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 100, frame: 300);
            var rules = MakeSpeedRules(0.7m, 1.0m);
            string speedPanel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string? moneyLine = speedPanel
                .Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .FirstOrDefault(l => l.StartsWith("- MoneyInstantCostMultiplier:", StringComparison.Ordinal));
            Assert(moneyLine != null &&
                   moneyLine.Contains("0.7", StringComparison.Ordinal) &&
                   moneyLine.Contains("B9", StringComparison.Ordinal) &&
                   moneyLine.Contains("merge_city", StringComparison.Ordinal) &&
                   moneyLine.Contains("Influence", StringComparison.Ordinal),
                $"MoneyInstantCostMultiplier line must cross-link merge_city Influence quirk B9:\n{speedPanel}");
            Assert(speedPanel.Contains("- InfluenceInstantCostMultiplier: 1", StringComparison.Ordinal),
                $"InfluenceInstantCostMultiplier line must remain intact:\n{speedPanel}");
        });

        run("MR16-Beta-3: military:operations renders DLC6 inactive caveat when ExpansionActive != true and isolates foreign AgentCap", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 150, frame: 500);
            view.Diplomacy.ExpansionActive = false;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 0m, AgentHardCap = 4m }
            };

            string opsFalse = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsFalse.Contains("DLC6 is inactive", StringComparison.Ordinal) &&
                   opsFalse.Contains("AgentCap=0/4 is unused", StringComparison.Ordinal) &&
                   opsFalse.Contains("7 DLC6 agent ops blocked", StringComparison.Ordinal) &&
                   opsFalse.Contains("base-game Stealth stays active", StringComparison.Ordinal),
                $"ExpansionActive=false must emit DLC6 inactive caveat with observed AgentCap=0/4:\n{opsFalse}");

            // Unobserved ExpansionActive=null and null OwnAgentCap -> fail-closed (never fabricate 0/4!)
            view.Diplomacy.ExpansionActive = null;
            view.LateWarTelemetry = null;
            string opsNull = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsNull.Contains("DLC6 is inactive/unconfirmed", StringComparison.Ordinal) &&
                   opsNull.Contains("ExpansionActive=unknown", StringComparison.Ordinal) &&
                   opsNull.Contains("AgentCap is unused", StringComparison.Ordinal) &&
                   !opsNull.Contains("0/4", StringComparison.Ordinal) &&
                   opsNull.Contains("7 DLC6 agent ops blocked", StringComparison.Ordinal) &&
                   opsNull.Contains("base-game Stealth stays active", StringComparison.Ordinal),
                $"ExpansionActive=null with missing OwnAgentCap must stay fail-closed without fabricating 0/4:\n{opsNull}");

            // Spoofed foreign LateWarTelemetry must never leak into AgentCap clause.
            view.Diplomacy.ExpansionActive = false;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 2,
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 9m, AgentHardCap = 9m }
            };
            string opsSpoof = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(!opsSpoof.Contains("9/9", StringComparison.Ordinal) &&
                   opsSpoof.Contains("AgentCap is unused", StringComparison.Ordinal),
                $"Spoofed foreign LateWarTelemetry must be ignored:\n{opsSpoof}");

            // ExpansionActive=true omits the DLC6 inactive caveat.
            view.Diplomacy.ExpansionActive = true;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 1m, AgentHardCap = 4m }
            };
            string opsActive = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(!opsActive.Contains("DLC6 is inactive", StringComparison.Ordinal) &&
                   !opsActive.Contains("7 DLC6 agent ops blocked", StringComparison.Ordinal),
                $"ExpansionActive=true must omit DLC6 inactive caveat:\n{opsActive}");
        });

        run("MR16-Beta-4: military:air labels missile squadrons Silo= (and siloId=), keeps aircraft Airfield=, cleans line 603, and stays < 12,000 chars", () =>
        {
            var view = BuildBaseView(seat: 0, width: 100, height: 40, turn: 356, frame: 1200);
            int[] airportTiles = { 12 * 100 + 20, 15 * 100 + 30, 18 * 100 + 40, 22 * 100 + 50 };
            int silo1 = 19 * 100 + 44, silo2 = 9 * 100 + 69, silo3 = 10 * 100 + 70;
            view.Military.AirportTileIndices.AddRange(airportTiles);
            view.Military.MissileSiloTileIndices.AddRange(new[] { silo1, silo2, silo3 });

            // Missile squadron 1 (identified by CruiseMissile unit def)
            view.Military.OwnSquadrons.Add(MakeSquadron(42456UL, silo1, "AirUnit_Era6_Common_CruiseMissile", "Cruise Missile", 1, null, 7201UL, "Normal", "None", 42457UL));
            // Missile squadron 2 (identified strictly by OwnSquadronType="Missile" on generic unit name, impaired silo)
            view.Military.OwnSquadrons.Add(MakeSquadron(42350UL, silo2, "GenericPayload", "Payload", 2, "Missile", 7202UL, "Inactive", "Disrupted", 42351UL));

            for (int s = 0; s < 4; s++)
            {
                view.Military.OwnSquadrons.Add(MakeSquadron(
                    (ulong)(43600 + s), airportTiles[s], "AirUnit_Era6_Common_MultiRoleFighters", "Multirole Fighter",
                    6, "Aircraft", (ulong)(7100 + s), "Normal", "None", (ulong)(43000 + s * 10)));
            }

            string[] cityNames = { "Haojing", "Carthage", "Assur", "Nineveh", "Babylon", "Susa", "Persepolis", "Memphis", "Thebes", "Ur" };
            var reqOil = new List<ResourceRequirementDto> { new() { ResourceName = "Oil", IsStrategic = true } };
            for (int c = 0; c < 10; c++)
            {
                var districts = new List<DistrictCompleteState>();
                var slots = new List<UnitSpawnSlotDto>();
                if (c < 4)
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(7100 + c), DefinitionName = "Extension_Base_Airport", TileIndex = airportTiles[c], Status = "Normal" });
                    slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = airportTiles[c] });
                }
                if (c == 0) districts.Add(new DistrictCompleteState { DistrictGuid = 7201UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = silo1, Status = "Normal" });
                if (c == 1)
                {
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7202UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = silo2, Status = "Normal" });
                    districts.Add(new DistrictCompleteState { DistrictGuid = 7203UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = silo3, Status = "Normal" });
                    slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = silo3 });
                }
                bool canMissile = c == 1;
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(800 + c), Name = cityNames[c], Status = "City",
                    Districts = districts, UnitSpawnSlots = slots,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 600f, ValidPlacementTilesTotalCount = 0, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 1200f },
                        new() { DefinitionName = "Extension_Base_Airport", Category = "Air", IsPositionable = true, IsAvailable = true, ProductionCost = 900f, ValidPlacementTilesTotalCount = c == 0 ? 8 : 0, ValidPlacementTiles = c == 0 ? new List<DistrictPlacementOptionDto> { new() { TileIndex = 21 * 100 + 45, Column = 45, Row = 21 } } : new List<DistrictPlacementOptionDto>(), RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 1800f },
                        new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ProductionCost = 1100f, ValidPlacementTilesTotalCount = c == 0 ? 14 : 0, ValidPlacementTiles = c == 0 ? new List<DistrictPlacementOptionDto> { new() { TileIndex = 20 * 100 + 45, Column = 45, Row = 20 } } : new List<DistrictPlacementOptionDto>(), RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2200f },
                        new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "AirUnit", IsPositionable = false, IsAvailable = c < 4, FailureFlags = c < 4 ? "None" : "NoAirSpawnPointAvailable", ProductionCost = 1600f, ExactTurnsToBuild = 1, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 3200f },
                        new() { DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false, IsAvailable = canMissile, FailureFlags = canMissile ? "None" : "NoMissileSpawnPointAvailable", ProductionCost = 1000f, ExactTurnsToBuild = 1, RequiredResources = reqOil, CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2000f }
                    }
                });
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Length < 12000,
                $"10-city + 6-squadron military:air panel must stay < 12,000 chars (got {airPanel.Length}):\n{airPanel}");

            var lines = airPanel.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            string m1Line = lines.First(l => l.Contains("squadronId=42456", StringComparison.Ordinal) && l.Contains("districtId=7201", StringComparison.Ordinal));
            string m2Line = lines.First(l => l.Contains("squadronId=42350", StringComparison.Ordinal) && l.Contains("districtId=7202", StringComparison.Ordinal));
            string a1Line = lines.First(l => l.Contains("squadronId=43600", StringComparison.Ordinal) && l.Contains("districtId=7100", StringComparison.Ordinal));

            Assert(m1Line.Contains("Silo=`districtId=7201`", StringComparison.Ordinal) &&
                   !m1Line.Contains("Airfield=", StringComparison.Ordinal),
                $"Missile squadron 42456 must render Silo= instead of Airfield=:\n{m1Line}");
            Assert(m2Line.Contains("Silo=`districtId=7202`", StringComparison.Ordinal) &&
                   m2Line.Contains("[SILO IMPAIRED: Status=`Inactive`, Inactive=`Disrupted`]", StringComparison.Ordinal) &&
                   !m2Line.Contains("Airfield=", StringComparison.Ordinal),
                $"OwnSquadronType=Missile squadron 42350 must render Silo= and SILO IMPAIRED:\n{m2Line}");
            Assert(a1Line.Contains("Airfield=`districtId=7100`", StringComparison.Ordinal) &&
                   !a1Line.Contains("Silo=", StringComparison.Ordinal),
                $"Aircraft squadron 43600 must continue rendering Airfield=:\n{a1Line}");

            // Patrol labels distinguish siloId vs airfieldId.
            var labels = EnginePanelInspector.BuildOwnPatrolUnitLabels(view);
            Assert(labels[42457UL].Contains("siloId=7201", StringComparison.Ordinal) &&
                   !labels[42457UL].Contains("airfieldId=", StringComparison.Ordinal) &&
                   labels[43000UL].Contains("airfieldId=7100", StringComparison.Ordinal),
                $"BuildOwnPatrolUnitLabels must label missile units siloId= and aircraft airfieldId=.");

            // AirProduction.cs:603 wording clarity (preserving Round28 required phrase).
            Assert(airPanel.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city (checked per city)", StringComparison.Ordinal) &&
                   airPanel.Contains("= 0 new tiles.", StringComparison.Ordinal) &&
                   !airPanel.Contains("=0 new.", StringComparison.Ordinal),
                $"AirProduction line 603 must be clarified cleanly without truncated '=0 new.':\n{airPanel}");
        });

        run("MR16-Beta-5: Confirmation / LockedByBattle hints avoid circular phrasing and use exact army_upkeep tool name", () =>
        {
            var view = BuildBaseView(seat: 2, width: 20, height: 10, turn: 210, frame: 777);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 45, Column = 5, Row = 2, VisibilityState = "LiveVisible" });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 2, TileIndex = 44, Column = 4, Row = 2,
                OwnCondition = new() { IsLockedByBattle = true }
            });

            // 1. Ally reinforcement candidate routing hint uses army_upkeep(op="reinforce"/"move_reinforce"), never join_battle.
            var allyBattle = new BattleCompleteState
            {
                BattleGuid = 47366UL, BattleType = null, ArenaSize = -1,
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                IsFinished = false, BattleState = BattleActionPolicy.StateConfirmation,
                BattleTileIndex = 45, BattleColumn = 5, BattleRow = 2,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2, ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnGroupRole = "Attacker", OwnContenderVerified = false, CurrentTurn = -1,
                    BattleState = BattleActionPolicy.StateConfirmation
                }
            };
            string routingHint = EnginePanelInspector.FormatBattleCommandRoutingHint(allyBattle, view);
            Assert(routingHint.Contains("army_upkeep(op=\"reinforce\", armyId=..., battleId=47366)", StringComparison.Ordinal) &&
                   routingHint.Contains("move_reinforce", StringComparison.Ordinal) &&
                   !routingHint.Contains("join_battle", StringComparison.Ordinal),
                $"Ally routing hint must cite army_upkeep reinforce/move_reinforce instead of join_battle:\n{routingHint}");

            // 2. BattleTurnPanel for ally reinforcement candidate avoids circular hint & join_battle.
            view.Military.ActiveBattles.Add(allyBattle);
            string allyTurnPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:47366");
            Assert(allyTurnPanel.Contains("ally reinforcement candidate", StringComparison.Ordinal) &&
                   allyTurnPanel.Contains("army_upkeep(op=\"reinforce\"", StringComparison.Ordinal) &&
                   !allyTurnPanel.Contains("join_battle", StringComparison.Ordinal) &&
                   !allyTurnPanel.Contains("Use a battleId from", StringComparison.Ordinal),
                $"battle:47366 ally candidate panel must avoid circular hint and cite army_upkeep:\n{allyTurnPanel}");

            // 3. Roster reading & BattleControlSummary explain LockedByBattle when Active battles involving you=0.
            string roster = EnginePanelInspector.MilitaryRosterReading(view);
            Assert(roster.Contains("Active battles involving you=0", StringComparison.Ordinal) &&
                   roster.Contains("IsLockedByBattle=true", StringComparison.Ordinal) &&
                   roster.Contains("army_upkeep(op=\"reinforce\"/\"move_reinforce\")", StringComparison.Ordinal),
                $"MilitaryRosterReading must clarify LockedByBattle when Active battles involving you=0:\n{roster}");

            view.Military.ActiveBattles.Clear();
            string controlNoMarker = EnginePanelInspector.BattleControlSummary(view);
            Assert(controlNoMarker.Contains("No active battle under your control is confirmed.", StringComparison.Ordinal) &&
                   controlNoMarker.Contains("LockedByBattle", StringComparison.Ordinal) &&
                   controlNoMarker.Contains("army_upkeep(op=\"reinforce\"/\"move_reinforce\")", StringComparison.Ordinal) &&
                   !controlNoMarker.Contains("battle slot", StringComparison.Ordinal),
                $"BattleControlSummary without public marker must stay accurate and explain LockedByBattle:\n{controlNoMarker}");

            // 4. Unobserved foreign Confirmation battle fails closed with non-circular missing text (zero leak of 47366/State).
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 47366UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                IsFinished = false, BattleState = BattleActionPolicy.StateConfirmation
            });
            string foreignMissing = EnginePanelInspector.InspectPanel(view, "military", "battle:47366");
            Assert(foreignMissing.Contains("No matching participant battle", StringComparison.Ordinal) &&
                   !foreignMissing.Contains("Use a battleId from", StringComparison.Ordinal) &&
                   !foreignMissing.Contains("47366", StringComparison.Ordinal) &&
                   foreignMissing.Contains("army_upkeep(op=\"reinforce\"/\"move_reinforce\")", StringComparison.Ordinal),
                $"Unobserved foreign battle:47366 must fail closed without circular hint:\n{foreignMissing}");

            // 5. Observed third-party public Confirmation battle marker retains Observer only & clarifies LockedByBattle.
            view.Military.ActiveBattles.Clear();
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 0UL, ViewerBattleSlot = 0, BattleType = null, ArenaSize = -1,
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                IsFinished = false, BattleState = BattleActionPolicy.StateConfirmation,
                BattleTileIndex = 45, BattleColumn = 5, BattleRow = 2
            });
            string controlObserved = EnginePanelInspector.BattleControlSummary(view);
            Assert(controlObserved.Contains("Observer only.", StringComparison.Ordinal) &&
                   controlObserved.Contains("No active battle under your control is confirmed.", StringComparison.Ordinal) &&
                   controlObserved.Contains("army_upkeep(op=\"reinforce\"/\"move_reinforce\")", StringComparison.Ordinal),
                $"Observed third-party Confirmation battle summary must retain Observer only and explain LockedByBattle:\n{controlObserved}");

            // 6. Batch2PanelRendering.cs must no longer suggest non-existent tool join_battle.
            string repo = FindRepoRoot();
            string b2Path = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "Batch2PanelRendering.cs");
            Assert(!File.ReadAllText(b2Path).Contains("use `join_battle`", StringComparison.Ordinal),
                "Batch2PanelRendering.cs must not direct players to non-existent tool `join_battle`.");
        });
    }

    private static MatchRulesSnapshotDto MakeSpeedRules(decimal? moneyMult, decimal? influenceMult) => new()
    {
        GameId = "mr16-beta-test",
        LoadId = "mr16-load",
        ExtractedTurn = 100,
        SandboxFrame = 300,
        GameSpeed = new GameSpeedRulesDto
        {
            DefinitionName = "GameSpeed_Endless",
            MoneyInstantCostMultiplier = moneyMult,
            InfluenceInstantCostMultiplier = influenceMult
        }
    };

    private static SquadronCompleteState MakeSquadron(
        ulong guid, int tile, string defName, string locName, int count,
        string? squadronType, ulong homeDistrictGuid, string status, string inactive, ulong firstUnitGuid) => new()
    {
        SquadronGuid = guid, OwnerEmpireIndex = 0, Column = tile % 100, Row = tile / 100, TileIndex = tile,
        SquadronState = "Idle", LeaderUnitDefinitionName = defName, UnitCount = count, OwnRosterVerified = true,
        IsLockedByBattle = false, IsLockedByAirStrike = false, IsInvisible = false,
        CombatStrength = 90f, AttackRange = 20f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 20f * count,
        OwnAwakeState = "Awake", OwnSquadronType = squadronType,
        OwnAirfieldDistrictGuid = homeDistrictGuid, OwnAirfieldStatus = status, OwnAirfieldInactiveFlags = inactive,
        Units = Enumerable.Range(0, count).Select(i => new UnitCompleteState
        {
            UnitGuid = firstUnitGuid + (ulong)i,
            DefinitionName = defName,
            LocalizedName = locName,
            CombatStrength = 90f,
            AttackRange = 20f,
            HealthRatio = 1f,
            IsPatrolling = false
        }).ToList()
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr16-beta-test", LoadId = "mr16-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln above AppContext.BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR16-Beta assertion failed: " + message);
    }
}
