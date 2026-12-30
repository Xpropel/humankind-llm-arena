using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunR47MilitaryDynamicSchemaTests(Action<string, Action> run)
    {
        static JsonObject CloneParams(string toolName)
        {
            var node = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;
            return node["function"]!["parameters"]!.AsObject();
        }

        static string[] ReadStringArray(JsonObject props, string propName, string keyword)
        {
            var prop = props[propName]?.AsObject();
            if (prop == null || !prop.TryGetPropertyValue(keyword, out var node) || node is not JsonArray arr)
                return Array.Empty<string>();
            return arr.Select(x => x?.GetValue<string>() ?? string.Empty).ToArray();
        }

        static EmpireCompleteHumanView LiveView(int seat = 0, int frame = 50)
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = seat;
            v.Meta.GameId = "r47-game";
            v.Meta.LoadId = "r47-load";
            v.Meta.Turn = 12;
            v.Meta.SandboxFrame = frame;
            v.Meta.BridgeVersion = "0.6.20";
            v.Meta.WorldWidth = 30;
            v.Meta.WorldHeight = 20;
            v.Meta.IsAlive = true;
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10, Column = 10, Row = 0, VisibilityState = "LiveVisible" },
                new() { TileIndex = 11, Column = 11, Row = 0, VisibilityState = "LiveVisible" },
                new() { TileIndex = 12, Column = 12, Row = 0, VisibilityState = "ExploredFogged" }
            };
            v.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 501,
                    OwnerEmpireIndex = seat,
                    TileIndex = 10,
                    Column = 10,
                    Row = 0,
                    IsLocked = false,
                    State = "StealingTerritory",
                    GoToDestinationTileIndex = 11,
                    CanHealNow = true,
                    CanUpgradeAnyNow = true,
                    UnitsTotalCount = 2,
                    OwnCondition = new OwnArmyConditionDto
                    {
                        AwakeState = "Awake",
                        HasGoToAction = true,
                        CanFurtherGoToAction = true,
                        IsLockedByBattle = false,
                        OwnRosterVerified = true
                    },
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = 601,
                            DefinitionName = "Unit_Artillery",
                            HealthRatio = 0.7f,
                            MovementRatio = 1f,
                            CanHealNow = true,
                            CanUpgradeNow = true,
                            UpgradeDefinitionName = "Unit_Modern_Artillery",
                            OwnAbilityTags = new List<string> { "Artillery", "Agent" }
                        },
                        new()
                        {
                            UnitGuid = 602,
                            DefinitionName = "Unit_Scout",
                            HealthRatio = 1f,
                            MovementRatio = 1f,
                            OwnAbilityTags = new List<string>()
                        }
                    }
                }
            };
            v.Military.VisibleForeignArmies = new List<ArmyCompleteState>();
            v.Military.OwnSquadrons = new List<SquadronCompleteState>();
            v.Military.ActiveBattles = new List<BattleCompleteState>();
            v.Military.ActiveSieges = new List<SiegeSummaryDto>();
            return v;
        }

        run("R47-1: Extensible military ops are documented strings without static enum while battle/siege keep compatibility enums", () =>
        {
            var stringParams = new (string Tool, string Param, string[] Canonical)[]
            {
                ("army_cursor_preview", "cursor", ArmyCursorCommands.Choices),
                ("army_cursor_order", "cursor", ArmyCursorCommands.Choices),
                ("army_upkeep", "op", DynamicActionSchemaPersonalizer.CanonicalArmyUpkeepOps),
                ("army_upkeep", "awakeState", DynamicActionSchemaPersonalizer.CanonicalAwakeStates),
                ("air_command", "op", DynamicActionSchemaPersonalizer.CanonicalAirOps),
                ("agent_action", "op", DynamicActionSchemaPersonalizer.CanonicalAgentOps)
            };

            foreach (var (tool, param, canonical) in stringParams)
            {
                var parameters = CloneParams(tool);
                var prop = parameters["properties"]![param]!.AsObject();
                Assert(prop["type"]!.GetValue<string>() == "string", $"{tool}.{param} must be string.");
                Assert(!prop.ContainsKey("enum"), $"{tool}.{param} must not have a rigid static enum.");
                string desc = prop["description"]!.GetValue<string>();
                foreach (string item in canonical)
                    Assert(desc.Contains(item, StringComparison.Ordinal), $"{tool}.{param} description missing '{item}'.");
            }

            // Compatibility check for EmpireTurnToolSession.OnlyManualBattleInput / CurrentCombatInput & HandoffRegressionTests
            var battleAction = CloneParams("battle_command")["properties"]!["action"]!.AsObject();
            var siegeAction = CloneParams("siege_command")["properties"]!["action"]!.AsObject();
            Assert(battleAction["enum"] is JsonArray ba && ba.Count == DynamicActionSchemaPersonalizer.CanonicalBattleActions.Length,
                "battle_command.action keeps compatibility enum in static catalog.");
            Assert(siegeAction["enum"] is JsonArray sa && sa.Count == DynamicActionSchemaPersonalizer.CanonicalSiegeActions.Length,
                "siege_command.action keeps compatibility enum in static catalog.");

            string upkeepDesc = TurnToolCatalog.AllSpecs["army_upkeep"].ShortDescription;
            Assert(upkeepDesc.Contains("squadronId", StringComparison.Ordinal) && upkeepDesc.Contains("heal/upgrade", StringComparison.Ordinal),
                "army_upkeep ShortDescription must keep squadronId heal/upgrade contract.");
        });

        run("R47-2: EnrichMilitarySchema never mutates shared catalog and is idempotent across repeated calls", () =>
        {
            string beforeCatalog = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition);
            var view = LiveView();
            var parameters = CloneParams("army_upkeep");

            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", parameters, view);
            string once = parameters.ToJsonString();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", parameters, view);
            string twice = parameters.ToJsonString();

            Assert(once == twice, "EnrichMilitarySchema must be idempotent when invoked twice.");
            Assert(JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition) == beforeCatalog,
                "EnrichMilitarySchema must never mutate TurnToolCatalog.AllSpecs.");
        });

        run("Territory cursor descriptions distinguish same-tile annexation before preview and submission", () =>
        {
            foreach (var tool in new[] { "army_cursor_preview", "army_cursor_order" })
            {
                var schema = CloneParams(tool);
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema(tool, schema, LiveView(2));
                var description = schema["properties"]!["cursor"]!["description"]!.GetValue<string>();
                Assert(description.Contains("different LiveVisible tile") &&
                    description.Contains("StealTerritory cannot target the army's own tile") &&
                    description.Contains("view_panel(tab=\"cultures\")"),
                    "The visible cursor contract must distinguish a new destination from the current tile.");
                Assert(!description.Contains("is available") && !description.Contains("is ready"),
                    "The cursor contract must not assert availability of a particular target.");
            }
        });

        run("R47-3: army_cursor_* examples reflect own roster size, formation count, and seat ownership", () =>
        {
            var singleUnit = LiveView();
            singleUnit.Military.OwnArmies[0].UnitsTotalCount = 1;
            singleUnit.Military.OwnArmies[0].Units.RemoveAt(1);
            var p1 = CloneParams("army_cursor_preview");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_preview", p1, singleUnit);
            var ex1 = ReadStringArray(p1["properties"]!.AsObject(), "cursor", "examples");
            Assert(!ex1.Contains("Move") && !ex1.Contains("Transfer") && ex1.Contains("Ransack"),
                "Single 1-unit army must not advertise Move split or Transfer merge.");
            Assert(!p1["properties"]!["cursor"]!.AsObject().ContainsKey("enum"), "cursor must remain enum-free.");

            var twoArmies = LiveView();
            twoArmies.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 502,
                OwnerEmpireIndex = 0,
                TileIndex = 11,
                Column = 11,
                Row = 0,
                UnitsTotalCount = 1,
                OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true },
                Units = new List<UnitCompleteState> { new() { UnitGuid = 603 } }
            });
            var p2 = CloneParams("army_cursor_order");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_order", p2, twoArmies);
            var ex2 = ReadStringArray(p2["properties"]!.AsObject(), "cursor", "examples");
            Assert(ex2.Contains("Move") && ex2.Contains("Transfer"),
                "Two own armies with a 2-unit source must advertise both Move and Transfer.");

            // Foreign army with matching GUID must never grant Transfer
            twoArmies.Military.OwnArmies[1].OwnerEmpireIndex = 1;
            var p3 = CloneParams("army_cursor_order");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_order", p3, twoArmies);
            var ex3 = ReadStringArray(p3["properties"]!.AsObject(), "cursor", "examples");
            Assert(!ex3.Contains("Transfer"), "Foreign-owned formation must never unlock Transfer.");
        });

        run("R47-4: army_upkeep live examples honor own state, awakeState alternatives, and never fabricate settler_found", () =>
        {
            var view = LiveView();
            view.Military.AirportTileIndices = new List<int> { 10 };
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 999,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleState = "Deployment",
                IsFinished = false,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, OwnContenderVerified = true }
            });
            var parameters = CloneParams("army_upkeep");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", parameters, view);
            var props = parameters["properties"]!.AsObject();
            var ops = ReadStringArray(props, "op", "examples");
            var awake = ReadStringArray(props, "awakeState", "examples");

            foreach (string expected in new[]
                     {
                         "heal", "upgrade", "ransack", "disband", "cancel_move", "cancel_annexation",
                         "cut_forest", "awake_state", "continue_routes", "airlift", "artillery_strike",
                         "reinforce", "move_reinforce", "move_cut_forest"
                     })
            {
                Assert(ops.Contains(expected), $"Expected live army_upkeep op '{expected}'.");
            }
            Assert(!ops.Contains("settler_found") && !ops.Contains("move_settler_found"),
                "Must not fabricate settler_found example without positive native settler evidence.");
            Assert(!awake.Contains("Awake") && awake.Length == 3 && awake.Contains("Sleep"),
                "Sole observed Awake state should offer the 3 alternative awakeState values.");

            // Wrong-seat army must yield empty examples
            view.Military.OwnArmies[0].OwnerEmpireIndex = 2;
            view.Military.ActiveBattles.Clear();
            var emptyParams = CloneParams("army_upkeep");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", emptyParams, view);
            Assert(ReadStringArray(emptyParams["properties"]!.AsObject(), "op", "examples").Length == 0,
                "Foreign army rows must never populate own army_upkeep examples.");
        });
        RunR277EmptyRouteRefusalTests(run,LiveView);
        run("SR37 U continue_routes binds a complete current selection and clears an older example", () =>
        {
            for(int seat=0;seat<4;seat++){
                var view=LiveView(seat,165);
                var first=view.Military.OwnArmies.Single();
                first.ArmyGuid=1266;
                var other=LiveView(seat,165).Military.OwnArmies.Single();other.ArmyGuid=696;
                view.Military.OwnArmies.Add(other);
                var p=CloneParams("army_upkeep");var props=p["properties"]!.AsObject();
                string Base()=>CloneParams("army_upkeep")["properties"]!["armyIds"]!.ToJsonString();
                string seed=Base();
                string Refresh(){
                    DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep",p,view);
                    Assert(!props["armyIds"]!.AsObject().ContainsKey("enum") && Base()==seed,"Shared catalog was changed.");
                    return props["armyIds"]!["description"]!.GetValue<string>();
                }
                string[] Choices()=>ReadStringArray(props,"armyIds","examples");
                var all=Refresh();
                Assert(all.Contains($"T12 E{seat} F165") && Choices().SequenceEqual(["696,1266"]) && Refresh()==all,
                    "Route selection was split, unordered or duplicated.");
                view.Meta.SandboxFrame=168;first.OwnCondition.CanFurtherGoToAction=false;
                var one=Refresh();
                Assert(Choices().SequenceEqual(["696"]) && !one.Contains("1266") && one.Contains("F168"),"Old menu persisted.");
                var args=new Dictionary<string,string>{{"op","continue_routes"},{"armyIds","696,1266"}};
                var (rejected,order)=SimulationOrderToolHandler.TranslateToBridgeCommand("prior","army_upkeep",args,view);
                Assert(order==null && rejected?.Contains("RouteSelection")==true,"Old selection was silently substituted.");
                args["armyIds"]="696";
                var (error,ok)=SimulationOrderToolHandler.TranslateToBridgeCommand("new","army_upkeep",args,view);
                Assert(error==null && ok?.ActionType=="further_actions" && ok.Parameters["armyIds"]=="696","Fresh selection rejected.");
                other.OwnCondition.CanFurtherGoToAction=false;
                Assert(Refresh().Contains("no eligible armies") && Choices().Length==0,"Empty selection was not cleared.");
                other.OwnCondition.CanFurtherGoToAction=true;first.OwnerEmpireIndex=(seat+1)%4;
                Assert(!Refresh().Contains("Live now:") && Choices().Length==0,"Foreign formation used.");
                first.OwnerEmpireIndex=seat;first.OwnCondition.CanFurtherGoToAction=null;
                Assert(!Refresh().Contains("Live now:") && Choices().Length==0,"Incomplete selection emitted.");
                first.OwnCondition.CanFurtherGoToAction=true;first.ArmyGuid=696;
                Assert(!Refresh().Contains("Live now:") && Choices().Length==0,"Repeated identity accepted.");
                first.ArmyGuid=1266;view.Meta.LoadId="";
                Assert(!Refresh().Contains("Live now:") && Choices().Length==0,"Unbound load.");
            }
        });
        run("R47-5: air_command requires verified unlocked own squadrons and agent_action obeys FoW visibility", () =>
        {
            var view = LiveView();
            view.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new()
                {
                    SquadronGuid = 801,
                    OwnerEmpireIndex = 0,
                    TileIndex = 10,
                    OwnRosterVerified = true,
                    SquadronState = "Idle",
                    IsLockedByBattle = false,
                    IsLockedByAirStrike = false,
                    CanFlyWholeSquadronNow = true,
                    UnitCount = 2,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 901, MovementRatio = 1f, OwnAbilityTags = new List<string> { "AirStrike" } },
                        new() { UnitGuid = 902, MovementRatio = 1f, OwnAbilityTags = new List<string> { "MissileStrike" } }
                    }
                },
                new()
                {
                    SquadronGuid = 802,
                    OwnerEmpireIndex = 0,
                    TileIndex = 10,
                    OwnRosterVerified = true,
                    SquadronState = "Idle",
                    IsLockedByBattle = false,
                    IsLockedByAirStrike = false,
                    UnitCount = 1,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 903, MovementRatio = 0f, OwnAbilityTags = new List<string> { "NuclearStrike" } }
                    }
                }
            };
            var airParams = CloneParams("air_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("air_command", airParams, view);
            var airOps = ReadStringArray(airParams["properties"]!.AsObject(), "op", "examples");
            foreach (string op in new[] { "fly_to", "air_strike", "patrol", "merge", "split", "disband", "missile_strike", "nuclear_strike" })
                Assert(airOps.Contains(op), $"Expected air_command op '{op}'.");

            // Unverified squadron yields no ready air ops
            view.Military.OwnSquadrons.RemoveAt(1);
            view.Military.OwnSquadrons[0].OwnRosterVerified = false;
            var airLocked = CloneParams("air_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("air_command", airLocked, view);
            Assert(ReadStringArray(airLocked["properties"]!.AsObject(), "op", "examples").Length == 0,
                "Unverified squadron must not advertise air_command ops.");

            // Fogged foreign army must NOT unlock track_army / disorganize_army (DLC6 active)
            view.Diplomacy.ExpansionActive = true;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 777, OwnerEmpireIndex = 1, TileIndex = 12 });
            var agentFog = CloneParams("agent_action");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", agentFog, view);
            var fogOps = ReadStringArray(agentFog["properties"]!.AsObject(), "op", "examples");
            Assert(fogOps.Contains("watch_city") && !fogOps.Contains("track_army") && !fogOps.Contains("disorganize_army"),
                "Fogged foreign army must not advertise track_army/disorganize_army.");

            // Live-visible foreign army unlocks them
            view.Military.VisibleForeignArmies[0].TileIndex = 11;
            var agentVis = CloneParams("agent_action");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", agentVis, view);
            var visOps = ReadStringArray(agentVis["properties"]!.AsObject(), "op", "examples");
            Assert(visOps.Contains("track_army") && visOps.Contains("disorganize_army"),
                "Live-visible foreign army should advertise track_army and disorganize_army.");
        });

        run("R47-6: battle_command and siege_command enforce seat isolation, manual mode, forbidden-op exclusion, and enum-free schemas", () =>
        {
            var view = LiveView();
            view.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 91,
                    BattleState = "Confirmation",
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    CanHumanInstantResolve = true,
                    AttackerConfirmationReady = false,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = "Confirmation",
                        ViewerRole = "Attacker",
                        OwnContenderVerified = true,
                        CanConfirmNow = true,
                        CanRequestInstantResolveNow = true,
                        CanSetAiControlNow = true,
                        RequireManualBattles = false
                    }
                },
                new()
                {
                    BattleGuid = 92,
                    BattleState = "Confirmation",
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 2,
                    CanHumanInstantResolve = true,
                    AttackerConfirmationReady = false,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = "Confirmation",
                        ViewerRole = "Attacker",
                        OwnContenderVerified = true,
                        CanConfirmNow = true,
                        CanRequestInstantResolveNow = true,
                        CanSetAiControlNow = true,
                        RequireManualBattles = true
                    }
                },
                // Another seat's battle must be ignored
                new()
                {
                    BattleGuid = 93,
                    BattleState = "Result",
                    IsFinished = true,
                    AttackerEmpireIndex = 1,
                    DefenderEmpireIndex = 2,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 1,
                        BattleState = "Result",
                        HasAcknowledgedPhase = false,
                        CanAcknowledgeResultNow = true
                    }
                },
                // Active siege battle matching ActiveSieges[0]
                new()
                {
                    BattleGuid = 200,
                    BattleState = "Siege",
                    IsFinished = false,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = "Siege",
                        ViewerRole = "Besieger",
                        OwnContenderVerified = true,
                        CanAbandonSiegeNow = true,
                        CanContinueSiegeNow = false
                    }
                }
            };
            view.Military.ActiveSieges = new List<SiegeSummaryDto>
            {
                new()
                {
                    SiegeGuid = 201,
                    BattleGuid = 200,
                    BesiegerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    ViewerRole = "Besieger",
                    SiegeState = "None",
                    CanLaunchAssault = true,
                    WaitingForBesiegerFirstAction = false
                }
            };

            // Enum-present compatibility path: battle 92's RequireManualBattles must strip instant globally & from description
            var bp = CloneParams("battle_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", bp, view, requireManualBattles: true, replyOnly: false);
            var bProps = bp["properties"]!.AsObject();
            var bActions = ReadStringArray(bProps, "action", "enum");
            var bIds = ReadStringArray(bProps, "battleId", "enum");
            string bDesc = bProps["action"]!["description"]!.GetValue<string>();
            Assert(bIds.SequenceEqual(new[] { "91", "92" }), "Only viewer-participating battles 91 and 92 should appear.");
            Assert(bActions.Contains("confirm") && !bActions.Contains("instant") && !bDesc.Contains("instant"),
                "Manual battle constraint must remove instant from both enum and per-battle description.");
            Assert(bProps["enabled"]!["enum"]!.AsArray().Single()!.GetValue<bool>() == false,
                "Manual battle mode must constrain enabled enum to [false].");
            foreach (string forbidden in new[] { "end_unstack", "stop_waiting_third_party", "swap_deploying_unit" })
                Assert(!bActions.Contains(forbidden), $"Forbidden internal action '{forbidden}' must never appear.");

            // Enum-free future path works identically using examples
            var bpFree = CloneParams("battle_command");
            bpFree["properties"]!["action"]!.AsObject().Remove("enum");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", bpFree, view);
            var freeEx = ReadStringArray(bpFree["properties"]!.AsObject(), "action", "examples");
            Assert(freeEx.Contains("confirm") && !freeEx.Contains("instant") && !bpFree["properties"]!["action"]!.AsObject().ContainsKey("enum"),
                "Enum-free action schema must populate examples without re-adding rigid enum, and still drop instant when any battle is manual.");

            // Siege command narrows strictly to assault/abandon for besieger
            var sp = CloneParams("siege_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("siege_command", sp, view);
            var sActions = ReadStringArray(sp["properties"]!.AsObject(), "action", "enum");
            var sIds = ReadStringArray(sp["properties"]!.AsObject(), "battleId", "enum");
            Assert(sIds.SequenceEqual(new[] { "200" }) && sActions.Contains("assault") && sActions.Contains("abandon") && !sActions.Contains("sortie"),
                "Siege command must expose only besieger's live actions for battle 200.");

            // replyOnly=true restricts battle_command to mandatory ActiveBattle wake-up items (only b92 has surviving own unit)
            view.Military.ActiveBattles[0].BattleUnits = new List<BattleUnitDto>
            {
                new() { EmpireIndex = 0, IsVisibleToViewer = true, IsDead = true }
            };
            view.Military.ActiveBattles[1].BattleUnits = new List<BattleUnitDto>
            {
                new() { EmpireIndex = 0, IsVisibleToViewer = true, IsDead = false }
            };
            var bpReply = CloneParams("battle_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", bpReply, view, requireManualBattles: false, replyOnly: true);
            var replyIds = ReadStringArray(bpReply["properties"]!.AsObject(), "battleId", "enum");
            Assert(replyIds.SequenceEqual(new[] { "92" }),
                $"replyOnly must restrict battle_command to battle 92 (got: {string.Join(",", replyIds)}).");
        });
    }
}
