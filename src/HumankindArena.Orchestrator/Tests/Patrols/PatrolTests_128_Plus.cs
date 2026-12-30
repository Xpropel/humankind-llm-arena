using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_128_Plus(Action<string, Action> Run)
    {
        Run("128. Patrol #90 (#695): EndGameApproaching Strips Uninitialized TurnUntilEnd=0/LastNotification Defaults & Clarifies Match-Wide Triggers", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 470;
            view.Meta.EmpireIndex = 1;
            view.Meta.EmpireName = "Persians";
            view.Meta.GlobalEndGameStatus = "NotEnded";
            view.Meta.EndGameEraLimit = 6;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                OtherEmpireName = "Ming",
                OtherFactionName = "Civilization_Era4_MingChina",
                DiplomaticState = "Peace"
            });

            // Replicate exact raw struct reflection emitted on Turn 470 when E0 Ming had 1 end-game tech remaining:
            // EndGameCondition_EndGameResearchesDone leaves NotificationType=0 (LastNotification) and TurnUntilEnd=0!
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 1,
                    Turn = 470,
                    Category = "EndGameApproaching",
                    Summary = "EndGameApproaching [EndGameCause=AllResearchesDone, NotificationType=LastNotification, TurnUntilEnd=0, EmpireIndexes=0]",
                    Fields = new Dictionary<string, string>
                    {
                        ["EndGameCause"] = "AllResearchesDone",
                        ["NotificationType"] = "LastNotification",
                        ["TurnUntilEnd"] = "0",
                        ["EmpireIndexes"] = "0"
                    }
                },
                new()
                {
                    NotificationId = 2,
                    Turn = 470,
                    Category = "EndGameApproaching",
                    Summary = "EndGameApproaching [EndGameCause=SpaceRace, NotificationType=LastNotification, TurnUntilEnd=0]",
                    Fields = new Dictionary<string, string>
                    {
                        ["EndGameCause"] = "SpaceRace",
                        ["NotificationType"] = "LastNotification",
                        ["TurnUntilEnd"] = "0"
                    }
                },
                new()
                {
                    NotificationId = 3,
                    Turn = 470,
                    Category = "EndGameApproaching",
                    Summary = "EndGameApproaching [EndGameCause=TurnLimit, NotificationType=FirstNotification, TurnUntilEnd=20]",
                    Fields = new Dictionary<string, string>
                    {
                        ["EndGameCause"] = "TurnLimit",
                        ["NotificationType"] = "FirstNotification",
                        ["TurnUntilEnd"] = "20"
                    }
                }
            };

            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, manuals, null, null, 600);

            // (a) AllResearchesDone & SpaceRace MUST strip spurious TurnUntilEnd=0 / LastNotification defaults and explain exact IL semantics
            Assert(!prompt.Contains("TurnUntilEnd=0", StringComparison.OrdinalIgnoreCase) &&
                   !prompt.Contains("NotificationType=LastNotification", StringComparison.OrdinalIgnoreCase) &&
                   prompt.Contains("1` final-era End-Game Technology remaining", StringComparison.OrdinalIgnoreCase) &&
                   prompt.Contains("Ming", StringComparison.OrdinalIgnoreCase) &&
                   prompt.Contains("Advance Warning, NOT ended yet", StringComparison.OrdinalIgnoreCase) &&
                   prompt.Contains("Mars Colony", StringComparison.OrdinalIgnoreCase),
                $"EndGameApproaching formatting failed for AllResearchesDone/SpaceRace.\nPrompt [L2.2]:\n{prompt}");

            // (b) TurnLimit MUST preserve genuine TurnUntilEnd countdown
            Assert(prompt.Contains("`20` turn(s) remaining until `MatchTurnLimit`", StringComparison.OrdinalIgnoreCase),
                "EndGameApproaching(TurnLimit) must preserve real TurnUntilEnd count.");

            // (c) [L2.3] & [L1.1] Charter explicitly state match-wide (ANY Major Empire) semantics and GlobalEndGameStatus lifecycle
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            Assert(prompt.Contains("active conditions unknown", StringComparison.OrdinalIgnoreCase) &&
                   !prompt.Contains("Standard triggers are match-wide", StringComparison.OrdinalIgnoreCase) &&
                   prompt.Contains("flips to `LastTurn` [1 final playable turn] -> `EndGame`", StringComparison.OrdinalIgnoreCase) &&
                   m00.Contains("Match-Wide — triggered by ANY Major Empire", StringComparison.OrdinalIgnoreCase),
                "[L2.3] and [L1.1] must explicitly document match-wide End-Game trigger semantics.");
        });

        Run("129. Patrol #91 (#696): Live EndGameStatus LastTurn/GameOver Parity, Legacy Bridge Fallback & Ch.01 AllResearchesDone Sequence", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) Bridge v0.5.14 live GlobalEndGameStatus="LastTurn" displays FINAL TURN & TurnsRemaining=0
            var lastTurnView = BuildBaseEra1View();
            lastTurnView.Meta.Turn = 473;
            lastTurnView.Meta.GlobalEndGameStatus = "LastTurn";
            lastTurnView.Meta.EndGameEraLimit = 6;
            var (ltPrompt, _) = TurnPromptAssembler.Assemble(lastTurnView, manuals, null, null, 600);
            Assert(ltPrompt.Contains("TurnsRemaining=`0` (FINAL TURN") &&
                   ltPrompt.Contains("GlobalEndGameStatus=`LastTurn`") &&
                   ltPrompt.Contains("FINAL PLAYABLE TURN") &&
                   !ltPrompt.Contains("TurnsRemaining=`127`"),
                $"[L2.3] must show FINAL TURN & TurnsRemaining=0 when GlobalEndGameStatus=LastTurn. Got:\n{ltPrompt}");

            // (b) Legacy Bridge <= 0.5.13 fallback: frozen GlobalEndGameStatus="NotEnded" + same-turn EndGame(AllResearchesDone)
            //     notification MUST still upgrade [L2.3] to FINAL TURN (LastTurn, Cause=AllResearchesDone, TurnsRemaining=0)!
            var legacyFallbackView = BuildBaseEra1View();
            legacyFallbackView.Meta.Turn = 473;
            legacyFallbackView.Meta.GlobalEndGameStatus = "NotEnded";
            legacyFallbackView.Meta.EndGameEraLimit = 6;
            legacyFallbackView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 99,
                    Turn = 473,
                    Category = "EndGame",
                    Summary = "EndGame [EndGameCause=AllResearchesDone]",
                    Fields = new Dictionary<string, string> { ["EndGameCause"] = "AllResearchesDone" }
                }
            };
            var (legPrompt, _) = TurnPromptAssembler.Assemble(legacyFallbackView, manuals, null, null, 600);
            Assert(legPrompt.Contains("TurnsRemaining=`0` (FINAL TURN (Cause=`AllResearchesDone`)") &&
                   legPrompt.Contains("GlobalEndGameStatus=`LastTurn`") &&
                   !legPrompt.Contains("GlobalEndGameStatus=`NotEnded`"),
                $"Legacy Bridge <= 0.5.13 fallback must upgrade same-turn EndGame notification to LastTurn / FINAL TURN.");

            // (c) ArenaMatchRunner.IsMatchOngoing plays LastTurn and terminates cleanly on EndGame OR SandboxState_GameOver
            Assert(ArenaMatchRunner.IsMatchOngoing("NotEnded", "SandboxState_TurnMain") &&
                   ArenaMatchRunner.IsMatchOngoing("LastTurn", "SandboxState_TurnMain") &&
                   !ArenaMatchRunner.IsMatchOngoing("EndGame", "SandboxState_TurnMain") &&
                   !ArenaMatchRunner.IsMatchOngoing("NotEnded", "SandboxState_GameOver") &&
                   !ArenaMatchRunner.IsMatchOngoing("LastTurn", "SandboxState_GameOver"),
                "IsMatchOngoing must play LastTurn and halt immediately on EndGame or SandboxState_GameOver.");

            // (d) Ch.01 documents AllResearchesDone and LastTurn -> EndGame 1-final-turn sequence
            string ch01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            Assert(ch01.Contains("AllResearchesDone") &&
                   ch01.Contains("LastTurn") &&
                   ch01.Contains("1 final playable turn"),
                "Ch.01 must document AllResearchesDone and the LastTurn -> EndGame sequence.");
        });

        Run("130. Patrol #92 (#698/#700): Single move and remove validate their own receipts and exact rows", () =>
        {
            foreach (string op in new[] { "move", "remove" })
            {
                var before=ExplicitQueueView();
                before.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=31,DefinitionName="Market",TargetTileIndex=-1 });
                var args=new Dictionary<string,string> { ["op"]=op,["cityId"]="791" };
                if (op=="remove") args["index"]="1";
                if (op=="move") { args["from"]="1"; args["to"]="0"; }
                var plan=Tools.EditableQueueToolHandler.MakeQueuePlan(before,"edit",args,false);
                string action=op=="move"?"reorder_construction":"remove_construction";
                Assert(plan.Orders.Single().ActionType==action,"An edit expanded into unrelated orders.");
                var after=ExplicitQueueView(6);
                var rows=after.Settlements[0].ConstructionQueue;
                if(op=="move")
                {
                    Assert(!Tools.EditableQueueToolHandler.MatchesQueueEdit(before,after,plan.Orders,false),
                        "A move dropped the Market row.");
                    rows[0].QueueIndex=1;
                    rows.Add(new() { QueueIndex=0,ConstructionId=31,DefinitionName="Market",TargetTileIndex=-1 });
                }
                foreach (bool accepted in new[] { false,true })
                {
                    int reads=0;
                    var outcome=Tools.EditableQueueToolHandler.ExecuteSteps(before,plan,(_,_)=>Task.CompletedTask,
                        cmd=>Task.FromResult(new GameActionResultDto
                        {
                            ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=accepted,
                            OrderType=op switch { "remove"=>"OrderRemoveConstructionAt",
                                _=>"OrderMoveConstructionInConstructionQueue" },
                            OrderResponse=accepted?"Valid":"Rejected",Message="engine"
                        }),
                        _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(after);}, CancellationToken.None).GetAwaiter().GetResult();
                    var ticket=outcome.AuditedActions.Single().Res;
                    Assert(outcome.Succeeded==accepted && ticket.Succeeded==accepted && reads==(accepted?1:0) &&
                        ticket.Message=="engine" && (accepted?ticket.OutcomeKind==OrderOutcomeKind.Applied:outcome.ErrorCode=="Rejected"),
                        $"Bad {op} outcome or a rejection was treated as a confirmed edit.");
                }
            }
        });

        Run("131. 4-Model Zero-Sum Winner-Take-All Prompt, Hidden Match Horizon & LastHumanStanding Ruleset Parity", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string sysPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(
                0, "Babylonians", maxTurns: 0, totalEmpires: 4, endGameConditions: "EndGameDefinition_LastHumanStanding");

            Assert(sysPrompt.Contains("long-horizon grand strategy match", StringComparison.OrdinalIgnoreCase) &&
                   sysPrompt.Contains("strict zero-sum, winner-take-all competition", StringComparison.OrdinalIgnoreCase) &&
                   sysPrompt.Contains("only 1st place wins; ranks 2–4 are all equally defeated", StringComparison.OrdinalIgnoreCase) &&
                   sysPrompt.Contains("Last Human Standing", StringComparison.OrdinalIgnoreCase) &&
                   !sysPrompt.Contains("3000") &&
                   !sysPrompt.Contains("0-turn", StringComparison.OrdinalIgnoreCase),
                $"System prompt must use positive long-horizon zero-sum Winner-Take-All framing with hidden turn cap.\nGot:\n{sysPrompt}");

            var view = BuildBaseEra1View();
            view.Meta.Turn = 12;
            view.Meta.GlobalEndGameStatus = "NotEnded";
            view.Meta.GameSpeedMultiplier = 0.5f;
            view.Meta.EndGame = new(){ ActiveDefinitionName="EndGameDefinition_LastHumanStanding" };
            var (turnPrompt, _) = TurnPromptAssembler.Assemble(
                view, manuals, null, null, matchMaxTurns: 0, publicFameEraStars: null, endGameConditions: "UnverifiedConfig");

            Assert(turnPrompt.Contains("# [L2] Turn 12 Empire Situational Overview") &&
                   turnPrompt.Contains("Match Clock & End-Game Status**: Turn=`12` | EndGameRules=`Last Human Standing`") &&
                   !turnPrompt.Contains("Era Stars, final-era Techs, and Space Race do NOT end this match") &&
                   !turnPrompt.Contains("UnverifiedConfig") &&
                   turnPrompt.Contains("Zero-Sum Winner-Take-All Victory") &&
                   !turnPrompt.Contains("3000") &&
                   !turnPrompt.Contains("TurnsRemaining=") &&
                   !turnPrompt.Contains("MatchTurnLimit"),
                $"Turn prompt must hide fixed turn limits and render Last Human Standing ruleset cleanly.");

            // LastTurn with matchMaxTurns=0 must NOT print bogus '/ 0'
            view.Meta.GlobalEndGameStatus = "LastTurn";
            var (ltNoLimit, _) = TurnPromptAssembler.Assemble(
                view, manuals, null, null, matchMaxTurns: 0, publicFameEraStars: null, endGameConditions: "EndGameDefinition_LastHumanStanding");
            Assert(ltNoLimit.Contains("Turn=`12`, **TurnsRemaining=`0` (FINAL TURN") &&
                   !ltNoLimit.Contains("12 / 0"),
                "LastTurn with hidden turn cap must never render '12 / 0'.");

            // Default ExposeMatchMaxTurnsToLlm must be false
            var defCfg = new ArenaMatchConfig();
            Assert(!defCfg.ExposeMatchMaxTurnsToLlm, "ArenaMatchConfig.ExposeMatchMaxTurnsToLlm must default to false.");
        });

        Run("132. Patrol #93 (#1-#5): found_outpost Status/Tribe, NarrativeEvent LegacyTrait, Simultaneous Culture Claim, Fresh-City Stability Band, & FoW-Safe Route Turns", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var okRes = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid", Message = "OK" };

            // (a) #1: found_outpost with empty afterTerr.SettlementStatus="" and newest==null MUST resolve Status=BeingSettled (never blank Status=) and echo intact founding army
            var fBefore = BuildBaseEra1View();
            fBefore.Meta.WorldWidth = 80;
            fBefore.Economy.InfluenceStock = 5f;
            fBefore.Settlements.Clear();
            fBefore.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 32, OwnerEmpireIndex = -1, SettlementStatus = "" });
            fBefore.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2510, Column = 30, Row = 31, TerritoryIndex = 32 });
            fBefore.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 688UL, Column = 30, Row = 31, TileIndex = 2510, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 746UL, MovementRatio = 0.5f } }
            });
            var fAfterNoSett = BuildBaseEra1View();
            fAfterNoSett.Meta.WorldWidth = 80;
            fAfterNoSett.Economy.InfluenceStock = 1f;
            fAfterNoSett.Settlements.Clear();
            fAfterNoSett.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 32, OwnerEmpireIndex = 0, SettlementStatus = "" });
            fAfterNoSett.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 688UL, Column = 30, Row = 31, TileIndex = 2510, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 746UL, MovementRatio = 0f } }
            });
            var foCmd = new GameActionCommandDto
            {
                ActionType = "found_outpost",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "688", ["tileIndex"] = "2510" }
            };
            var (foOk1, foMsg1) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(0, foCmd, okRes, fBefore, fAfterNoSett);
            Assert(foOk1 && foMsg1.Contains("Status=BeingSettled") && !foMsg1.Contains("Status=)") && foMsg1.Contains("remains intact") && foMsg1.Contains("not consumed"),
                $"#1 found_outpost fallback must never emit empty Status= and must confirm founding army intact. Got: {foMsg1}");

            // With newest Settlement + Outpost Creation queue item -> echoes exact engine TurnsRemainingEstimate
            fAfterNoSett.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 771UL, Column = 30, Row = 31, MainTerritoryIndex = 32, Status = "BeingSettled",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { DefinitionName = "Instantiate_Extension_Camp_CampCenter", InvestedProduction = 14f, ProductionCost = 18f, TurnsRemainingEstimate = 1f }
                }
            });
            var (foOk2, foMsg2) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(0, foCmd, okRes, fBefore, fAfterNoSett);
            Assert(foOk2 && foMsg2.Contains("outpostId=771") && foMsg2.Contains("Status=BeingSettled") && foMsg2.Contains("14/18") && foMsg2.Contains("~`1`t to `Camp`"),
                $"#1 found_outpost with queued Outpost Creation must echo engine settle timer. Got: {foMsg2}");

            string ch01 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/01_neolithic_and_era_evolution.md"));
            Assert(ch01.Contains("does **not** consume the founding Tribe/Army unit"),
                "#1 Ch.01 must clarify founding an Outpost does not consume the founding Tribe unit.");

            // (b) #2: NarrativeEvent LegacyTrait token expansion + choose_narrative_event diff verifier
            string expandedTrait = MandatoryDecisionService.ExpandNarrativeEffectToken("LegacyTrait:LegacyTrait_Era0_Food", "NarrativeEvent_Regular404");
            Assert(expandedTrait.Contains("Permanent Legacy Trait:") && expandedTrait.Contains("LegacyTrait_Era0_Food"),
                $"#2 ExpandNarrativeEffectToken must expand LegacyTrait tokens. Got: {expandedTrait}");

            var evBefore = BuildBaseEra1View();
            evBefore.EraAndCulture.LegacyTraitNames = new List<string> { "LegacyTrait_Era0_DefaultTribe" };
            evBefore.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 800UL,
                DefinitionName = "NarrativeEvent_Regular404",
                Title = "A Thriving Legacy",
                Choices = new List<NarrativeChoiceDto>
                {
                    new() { ChoiceIndex = 0, Title = "Farmers", IsAvailable = true, EffectLines = new List<string> { "LegacyTrait:LegacyTrait_Era0_Food" } },
                    new() { ChoiceIndex = 1, Title = "Storytellers", IsAvailable = true, EffectLines = new List<string> { "LegacyTrait:LegacyTrait_Era0_Science" } }
                }
            });
            var evAfter = BuildBaseEra1View();
            evAfter.EraAndCulture.LegacyTraitNames = new List<string> { "LegacyTrait_Era0_DefaultTribe", "LegacyTrait_Era0_Food" };
            var evCmd = new GameActionCommandDto
            {
                ActionType = "choose_narrative_event",
                Parameters = new Dictionary<string, string> { ["eventGuid"] = "800", ["choiceIndex"] = "0" }
            };
            var (evOk, evMsg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(1, evCmd, okRes, evBefore, evAfter);
            Assert(evOk && evMsg.Contains("A Thriving Legacy") && evMsg.Contains("Farmers") &&
                   evMsg.Contains("ChoiceEffects=") && evMsg.Contains("PermanentLegacyTraitGained=") &&
                   evMsg.Contains("LegacyTrait_Era0_Food") && !evMsg.Contains("if applicable"),
                $"#2 choose_narrative_event must echo chosen title, expanded effects, and newly gained LegacyTrait. Got: {evMsg}");

            // (c) #3: [L2.3] lists Already Claimed by Other Empires & simultaneous-turn note; CultureUnavailable clarifies mid-turn claim
            var cView = BuildBaseEra1View();
            cView.EraAndCulture.CurrentEraIndex = 0;
            cView.EraAndCulture.CurrentFactionName = "Civilization_Era0_DefaultTribe";
            cView.EraAndCulture.IsNextEraUnlocked = true;
            cView.EraAndCulture.HasChosenNextFaction = false;
            cView.EraAndCulture.EraStarsEarned = 2;
            cView.EraAndCulture.EraStarsRequired = 1;
            cView.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Civilization_Era1_Assyria", LocalizedName = "Assyrians", Orientation = "Expansionist", Status = "Unlocked", IsAvailable = true },
                new() { FactionName = "Civilization_Era1_EgyptianKingdom", LocalizedName = "Egyptians", Orientation = "Builder", Status = "LockedByOthers", IsAvailable = false }
            };
            var (cPrompt, _) = TurnPromptAssembler.Assemble(cView, manuals, null, null, 0);
            Assert(cPrompt.Contains("simultaneous turns: another empire may claim a culture earlier in the same turn") &&
                   cPrompt.Contains("Already Claimed by Other Empires (unselectable)**: Egyptians (`Civilization_Era1_EgyptianKingdom`)"),
                "#3 [L2.3] must show rival-claimed cultures and simultaneous-turn claim note.");
            string? cErr = Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "evolve_culture",
                Parameters = new Dictionary<string, string> { ["factionName"] = "Civilization_Era1_EgyptianKingdom" }
            }, cView);
            Assert(cErr != null && cErr.Contains("CultureUnavailable") && cErr.Contains("simultaneous turns"),
                $"#3 CultureUnavailable error must explain simultaneous-turn mid-turn claiming. Got: {cErr}");

            // (d) #4: Numeric stability may disagree with the engine state immediately after a city change.
            var sView = BuildBaseEra1View();
            sView.Economy.PublicOrderCrisisThreshold = 30f;
            sView.Economy.PublicOrderEcstaticThreshold = 90f;
            var babylon = sView.Settlements[0];
            babylon.Status = "City";
            babylon.StabilityCurrent = 95f;
            babylon.StabilityTarget = 100f;
            babylon.CurrentPublicOrderState = "Unrest";
            babylon.TargetPublicOrderState = "Contentment";
            babylon.IsInCrisis = true;
            Assert(EnginePanelInspector.ResolveCurrentPublicOrderState(babylon, sView) == "Unrest" &&
                   EnginePanelInspector.IsSettlementInUnrest(babylon, sView),
                "#4 Engine public order and crisis must survive a disagreement with the percentage.");
            string buildMenu = EnginePanelInspector.FormatCitySelectableBuildMenu(babylon, sView);
            string cityPanel = EnginePanelInspector.InspectPanel(sView, "cities", babylon.SettlementGuid.ToString());
            var (sPrompt, _) = TurnPromptAssembler.Assemble(sView, manuals, null, null, 0);
            Assert(buildMenu.Contains("Stability=`95%->100%` [Unrest]") && !buildMenu.Contains("[Jubilation]") &&
                   cityPanel.Contains("`Unrest` -> `Contentment`") &&
                   sPrompt.Contains("`Unrest -> Contentment`") && sPrompt.Contains("IN UNREST"),
                $"#4 A city must retain its engine state in the build catalog, city panel and prompt.\nMenu={buildMenu}\nPanel={cityPanel}");

            // (e) #5: map_route flags VISIBLE foreign armies on intermediate steps, preserves FoW on ExploredFogged targets, and Bridge uses 1-based AstarStep.Turn
            var rView = BuildBaseEra1View();
            rView.Meta.WorldWidth = 80;
            rView.Meta.WorldHeight = 50;
            var scout = new ArmyCompleteState
            {
                ArmyGuid = 697UL, Column = 14, Row = 25, TileIndex = 25 * 80 + 14, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 698UL, MovementRatio = 0.5f } }
            };
            rView.Military.OwnArmies.Add(scout);
            int midTile = 26 * 80 + 14;
            int dstTile = 27 * 80 + 13;
            rView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = midTile, Column = 14, Row = 26, VisibilityState = "Visible", NodeFlags = "Stoppable" });
            rView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = dstTile, Column = 13, Row = 27, VisibilityState = "ExploredFogged", NodeFlags = "Stoppable" });
            rView.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 794UL, OwnerEmpireIndex = 72, Column = 14, Row = 26, TileIndex = midTile, CombatStrength = 14f });
            var preview = new RoutePreviewResponseDto
            {
                Succeeded = true, ArmyGuid = 697UL, OriginTileIndex = scout.TileIndex, TargetTileIndex = dstTile,
                TotalSteps = 2, TurnsRequired = 1, StepTileIndices = new List<int> { midTile, dstTile }
            };
            string routeOut = LiveMapDatabase.FormatRoutePreview(rView, scout, 13, 27, preview);
            Assert(routeOut.Contains("INTERSECTS VISIBLE FOREIGN ARMY ON ROUTE") &&
                   routeOut.Contains("[VisibleForeignArmy:794") &&
                   routeOut.Contains("Engine Turns Required**: `1` turn(s)") &&
                   routeOut.Contains("[EXPLORED FOG NOTICE]"),
                $"#5 map_route must flag visible foreign army on intermediate step, note ExploredFogged destination without leaking hidden units, and display accurate turns.\nGot:\n{routeOut}");

            string bridgeOrdersSrc = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs"));
            Assert(!bridgeOrdersSrc.Contains("path.Steps[i].Turn + 1"),
                "#5 MilitaryAndCombatOrders.PreviewArmyRoute must not add +1 to 1-based AstarStep.Turn.");
        });

        Run("133. Patrol #94 (#6-#9): Pending Era Transition Banner & 0-Sci ETA, attack(targetId) Auto-Hex, Battle Aftermath Summary & Ghost Filter, and Instant Heal Diagnostics", () =>
        {
            var okRes = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid", Message = "OK" };

            // (a) #6: Pending Era Transition banner on research & cities panels + no bogus ~1800t at 0 Sci/t
            var eraView = BuildBaseEra1View();
            eraView.EraAndCulture.CurrentEraIndex = 0;
            eraView.EraAndCulture.CurrentFactionName = "Civilization_Era0_DefaultTribe";
            eraView.EraAndCulture.HasChosenNextFaction = true;
            eraView.EraAndCulture.IsNextFactionConfirmed = true;
            eraView.EraAndCulture.NextFactionName = "Civilization_Era1_HittiteEmpire";
            eraView.Economy.ResearchNet = 0f;
            eraView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_01", LocalizedName = "Calendar", EraIndex = 1, State = "LockedByEra", Cost = 18f }
            };
            string resPanel = EnginePanelInspector.InspectPanel(eraView, "research", null);
            string citiesPanel = EnginePanelInspector.InspectPanel(eraView, "cities", null);
            Assert(resPanel.Contains("Pending Era Transition (Effective at Turn End)") &&
                   resPanel.Contains("Hittites") &&
                   resPanel.Contains("N/A (0 Sci/t)") &&
                   !resPanel.Contains("1800t") &&
                   citiesPanel.Contains("Pending Era Transition (Effective at Turn End)"),
                $"#6 Research & Cities panels must display Pending Era Transition banner and N/A (0 Sci/t).\nRes:\n{resPanel}\nCities:\n{citiesPanel}");

            // (b) #7: attack(armyId, targetId) without x,y auto-resolves visible target's TileIndex (FoW-safe) and rejects non-visible targetId cleanly
            var atkView = BuildBaseEra1View();
            atkView.Meta.WorldWidth = 76;
            atkView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 694UL, Column = 33, Row = 9, TileIndex = 9 * 76 + 33 });
            atkView.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 725UL, OwnerEmpireIndex = 72, Column = 32, Row = 10, TileIndex = 10 * 76 + 32, CombatStrength = 8f });
            var (atkErr,atkCmd)=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "call_atk1","attack",new(){{"armyId","694"},{"targetId","725"},{"mode","direct"},{"useInstantResolve","false"}},atkView);
            Assert(atkErr==null && atkCmd?.ActionType=="create_battle" && atkCmd.Parameters["targetGuid"]=="725" &&
                !atkCmd.Parameters.ContainsKey("targetTileIndex") && !atkCmd.Parameters.ContainsKey("tileIndex") &&
                atkCmd.Parameters["useInstantResolve"]=="false","The exact army ID and non-instant intent must survive without a guessed tile.");
            var (missErr,missCmd)=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand(
                "call_atk2","attack",new(){{"armyId","694"},{"targetId","99999"}},atkView);
            Assert(missCmd==null && missErr?.Contains("MissingAttackMode")==true,"Missing mode must never launch an attack.");

            // (c) #8: Battle outcome summary reports Winner, VictoryType, Casualties, XP, Wildlife Warmonger note, & Closed status; Bridge filters ghost dead armies
            var bBefore = BuildBaseEra1View();
            bBefore.Meta.EmpireIndex = 2;
            bBefore.Meta.NumberOfMajorEmpires = 4;
            bBefore.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 694UL, Column = 33, Row = 10, TerritoryIndex = 41, HealthRatio = 1f, CombatStrength = 56f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 695UL, HealthRatio = 1f, Experience = 0f },
                    new() { UnitGuid = 766UL, HealthRatio = 1f, Experience = 0f }
                }
            });
            bBefore.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 725UL, OwnerEmpireIndex = 72, Column = 32, Row = 10, HealthRatio = 1f, CombatStrength = 8f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 726UL, HealthRatio = 1f } }
            });
            bBefore.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 921UL, AttackerEmpireIndex = 2, DefenderEmpireIndex = 72,
                AttackerMainArmyGuid = 694UL, DefenderMainArmyGuid = 725UL, BattleState = "Confirmation", IsFinished = false
            });
            var bAfter = BuildBaseEra1View();
            bAfter.Meta.EmpireIndex = 2;
            bAfter.Meta.NumberOfMajorEmpires = 4;
            bAfter.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 694UL, Column = 33, Row = 10, TerritoryIndex = 41, HealthRatio = 0.95f, CombatStrength = 56f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 695UL, HealthRatio = 0.90f, Experience = 4.375f },
                    new() { UnitGuid = 766UL, HealthRatio = 0.90f, Experience = 2.625f }
                }
            });
            bAfter.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Category = "BattleAftermath",
                DataType = "BattleAftermathNotificationData",
                Fields = new Dictionary<string, string>
                {
                    ["BattleGUID"] = "921",
                    ["VictoryType"] = "Extermination",
                    ["AttackerEmpireIndex"] = "2",
                    ["AttackerResult"] = "Victory",
                    ["AttackerUnits"] = "4",
                    ["AttackerDeadUnits"] = "0",
                    ["DefenderEmpireIndex"] = "72",
                    ["DefenderResult"] = "Defeat",
                    ["DefenderUnits"] = "1",
                    ["DefenderDeadUnits"] = "1"
                }
            });
            var (batOk, batMsg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiff(
                2,
                new GameActionCommandDto { ActionType = "instant_resolve_battle", Parameters = new Dictionary<string, string> { ["battleGuid"] = "921" } },
                okRes, bBefore, bAfter);
            Assert(batOk && batMsg.Contains("CLOSED (Armies Unlocked)") &&
                   batMsg.Contains("Attacker (E2) VICTORY [Extermination]") &&
                   batMsg.Contains("Defender `1/1` killed") &&
                   batMsg.Contains("XP=`+7`") &&
                   batMsg.Contains("ELIMINATED/GONE") &&
                   batMsg.Contains("wildlife kills do not increment"),
                $"#8 Battle outcome summary must report winner, casualties, XP, elimination, wildlife note, and closed status. Got: {batMsg}");

            string milExtSrc = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs"));
            Assert(milExtSrc.Contains("!OnOwnTile(me.EmpireIndex, a.SimulationEntityGUID, a.TileIndex)") &&
                milExtSrc.Contains("!OnOwnTile(emp.EmpireIndex, a.SimulationEntityGUID, a.TileIndex)"),
                "Verify ownership and tile separately for each current and foreign army.");
            var hView=FieldView();
            hView.Economy.MoneyStock=14.5f;
            var squad=hView.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            var patient=squad.Units.Single(u=>u.UnitGuid==31);
            patient.HealthRatio=0.10f;patient.HealCostExact=21m;patient.HealCostKnown=true;
            patient.HealCost=21f;patient.CanHealNow=false;patient.HealFailureFlags="NotEnoughMoney";
            Assert(EnginePanelInspector.UnitCarePrice(patient,false)=="21" &&
                EnginePanelInspector.UnitCareStatus(patient,false).Contains("NotEnoughMoney"),
                "Preserve both the native unit price and the rejection.");
            var cmd=new GameActionCommandDto{ActionType="heal_units",Parameters=new(){{"entityGuid","33"},{"unitGuids","31"}}};
            var healErr=Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,hView);
            Assert(healErr!=null && healErr.Contains("HealUnavailable") && healErr.Contains("21"),
                $"Incorrect unit-level refusal. {healErr}");
        });

        Run("177. Patrol #95 (FB#1-#3 & Step D): Mid-Turn Era Star Progress Delta, Split-Army Live Diagnostics, Patient Same-Turn Move Settle & Step-D Barrier Observation", () =>
        {
            // (a) FB#1: Partial mid-turn Era Star progress surfaces immediately in move_army diff & cultures tab schema advertises live star progress
            var before = BuildBaseEra1View();
            before.EraAndCulture.CurrentEraIndex = 0;
            before.EraAndCulture.EraStarsEarned = 0;
            before.EraAndCulture.EraStarsRequired = 1;
            before.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Prehistoric_Knowledge", LocalizedName = "Knowledge Star", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 1, CurrentScore = 2f, NextThreshold = 5f }
            };
            before.Military.OwnArmies[0].Column = 10;
            before.Military.OwnArmies[0].Row = 10;
            before.Military.OwnArmies[0].TileIndex = 10 * 76 + 10;

            var after = BuildBaseEra1View();
            after.EraAndCulture.CurrentEraIndex = 0;
            after.EraAndCulture.EraStarsEarned = 0;
            after.EraAndCulture.EraStarsRequired = 1;
            after.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Prehistoric_Knowledge", LocalizedName = "Knowledge Star", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 1, CurrentScore = 3f, NextThreshold = 5f }
            };
            after.Military.OwnArmies[0].Column = 11;
            after.Military.OwnArmies[0].Row = 10;
            after.Military.OwnArmies[0].TileIndex = 10 * 76 + 11;
            after.Military.OwnArmies[0].Units[0].MovementRatio = 0.75f;

            var okBridge = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };
            var (mvOutcome, mvFeedback) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0,
                new GameActionCommandDto { ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["tileIndex"] = (10 * 76 + 11).ToString() } },
                okBridge, before, after);
            Assert(mvOutcome == OrderOutcomeKind.Applied &&
                   mvFeedback.Contains("[ERA STAR PROGRESS]", StringComparison.Ordinal) &&
                   mvFeedback.Contains("Knowledge Star (Scientist)", StringComparison.Ordinal) &&
                   mvFeedback.Contains("2 -> 3/5", StringComparison.Ordinal) &&
                   mvFeedback.Contains("need `+2`", StringComparison.Ordinal) &&
                   mvFeedback.Contains("view_panel(tab=\"cultures\")", StringComparison.Ordinal),
                $"FB#1 move_army diff must surface partial Era Star progress delta. Got: {mvFeedback}");

            string viewPanelSchema = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition);
            Assert(viewPanelSchema.Contains("live mid-turn Era Star progress", StringComparison.OrdinalIgnoreCase),
                $"FB#1 view_panel schema must advertise cultures tab live Era Star progress. Got: {viewPanelSchema}");

            // (a2) FB#11: Mid-turn Science curiosity completing queued technologies (with CurrentResearchStock staying 0->0)
            // surfaces TechsCompleted, NowResearching, Fame delta, AND Scientist Era Star progress immediately on move_army!
            var tBefore = BuildBaseEra1View();
            tBefore.Technology.CurrentResearchStock = 0f;
            tBefore.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_01", LocalizedName = "Calendar", State = "Available" },
                new() { DefinitionName = "Technology_Era1_02", LocalizedName = "Domestication", State = "Available" },
                new() { DefinitionName = "Technology_Era1_03", LocalizedName = "Carpentry", State = "Available" }
            };
            tBefore.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era1_01", LocalizedName = "Calendar", Cost = 18f, InvestedScience = 8f }
            };
            tBefore.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Scientist", LocalizedName = "Scientist Star", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 0f, NextThreshold = 4f }
            };
            var tAfter = BuildBaseEra1View();
            tAfter.Meta.OwnFame = tBefore.Meta.OwnFame + 50f;
            tAfter.Technology.CurrentResearchStock = 0f;
            tAfter.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_01", LocalizedName = "Calendar", State = "Completed" },
                new() { DefinitionName = "Technology_Era1_02", LocalizedName = "Domestication", State = "Completed" },
                new() { DefinitionName = "Technology_Era1_03", LocalizedName = "Carpentry", State = "Available" }
            };
            tAfter.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era1_03", LocalizedName = "Carpentry", Cost = 18f, InvestedScience = 2f }
            };
            tAfter.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Scientist", LocalizedName = "Scientist Star", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 2f, NextThreshold = 4f }
            };
            tAfter.Military.OwnArmies[0].Column = 22;
            tAfter.Military.OwnArmies[0].TileIndex = 15 * 76 + 22;
            var (tOut, tMsg) = Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0,
                new GameActionCommandDto { ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["tileIndex"] = (15 * 76 + 22).ToString() } },
                okBridge, tBefore, tAfter);
            Assert(tOut == OrderOutcomeKind.Applied &&
                   tMsg.Contains("TechsCompleted=[Calendar (`Technology_Era1_01`), Domestication (`Technology_Era1_02`)]", StringComparison.Ordinal) &&
                   tMsg.Contains("NowResearching=`Carpentry (`Technology_Era1_03`) 2/18`", StringComparison.Ordinal) &&
                   tMsg.Contains("Fame=`+50`", StringComparison.Ordinal) &&
                   tMsg.Contains("Scientist Star `0 -> 2/4`", StringComparison.Ordinal),
                $"FB#11 move_army diff must surface mid-turn completed techs, new research queue head, Fame delta, and Scientist star progress. Got: {tMsg}");

            // (b) FB#2: ValidateSplitArmyPreflight checks per-split-unit MP, adjacency, impassable, cliff; FormatArmyTransferFailureEcho surfaces live state + GoTo
            var sView = BuildBaseEra1View();
            sView.Military.OwnArmies[0].ArmyGuid = 697UL;
            sView.Military.OwnArmies[0].Column = 29;
            sView.Military.OwnArmies[0].Row = 13;
            sView.Military.OwnArmies[0].TileIndex = 13 * 76 + 29;
            sView.Military.OwnArmies[0].MovementSpeed = 4f;
            sView.Military.OwnArmies[0].GoToDestinationTileIndex = 13 * 76 + 30;
            sView.Military.OwnArmies[0].Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 698UL, DefinitionName = "Unit_Era0_Tribe", LandSpeed = 4f, MovementRatio = 0f },
                new() { UnitGuid = 752UL, DefinitionName = "Unit_Era0_Tribe", LandSpeed = 4f, MovementRatio = 1f }
            };
            sView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 13 * 76 + 29, Column = 29, Row = 13, TerritoryIndex = 38, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 1 }, Neighbors = new List<HexNeighborEdgeDto> { new() { Direction = "E", TileIndex = 13 * 76 + 30, Column = 30, Row = 13, HasRidge = false }, new() { Direction = "W", TileIndex = 13 * 76 + 28, Column = 28, Row = 13, HasRidge = true } } },
                new() { TileIndex = 13 * 76 + 30, Column = 30, Row = 13, TerritoryIndex = 38, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 1 } },
                new() { TileIndex = 13 * 76 + 28, Column = 28, Row = 13, TerritoryIndex = 38, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 1 } },
                new() { TileIndex = 13 * 76 + 27, Column = 27, Row = 13, TerritoryIndex = 38, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 1 } }
            };

            // Selected unit 752 has 4/4 MP -> adjacent non-cliff (30,13) MUST pass preflight even though stayed-behind unit 698 has 0 MP!
            string? okSplit = Tools.SimulationOrderToolHandler.ValidateSplitArmyPreflight(sView, new Dictionary<string, string>
            {
                ["armyGuid"] = "697", ["unitGuids"] = "752", ["tileIndex"] = (13 * 76 + 30).ToString()
            });
            Assert(okSplit == null, $"FB#2 split of full-MP unit 752 onto adjacent (30,13) should pass preflight. Got: {okSplit}");

            // Selected unit 698 has 0 MP -> ZeroMovementPoints with per-unit breakdown
            string? zeroMpErr = Tools.SimulationOrderToolHandler.ValidateSplitArmyPreflight(sView, new Dictionary<string, string>
            {
                ["armyGuid"] = "697", ["unitGuids"] = "698", ["tileIndex"] = (13 * 76 + 30).ToString()
            });
            Assert(zeroMpErr != null && zeroMpErr.Contains("ZeroMovementPoints") && zeroMpErr.Contains("752:4.0/4.0MP"),
                $"FB#2 splitting 0-MP unit must report per-unit MP breakdown. Got: {zeroMpErr}");

            // Distance 2 target (27,13) from live (29,13) -> DestinationNotAdjacent
            string? distErr = Tools.SimulationOrderToolHandler.ValidateSplitArmyPreflight(sView, new Dictionary<string, string>
            {
                ["armyGuid"] = "697", ["unitGuids"] = "752", ["tileIndex"] = (13 * 76 + 27).ToString()
            });
            Assert(distErr != null && distErr.Contains("DestinationNotAdjacent") && distErr.Contains("(29,13)"),
                $"FB#2 non-adjacent split target must report DestinationNotAdjacent with live position. Got: {distErr}");

            // Cliff edge (29,13)->(28,13) -> EdgeBlockedByCliff
            string? cliffErr = Tools.SimulationOrderToolHandler.ValidateSplitArmyPreflight(sView, new Dictionary<string, string>
            {
                ["armyGuid"] = "697", ["unitGuids"] = "752", ["tileIndex"] = (13 * 76 + 28).ToString()
            });
            Assert(cliffErr != null && cliffErr.Contains("EdgeBlockedByCliff"),
                $"FB#2 cliff-blocked split edge must report EdgeBlockedByCliff. Got: {cliffErr}");

            string splitEcho = Tools.SimulationOrderToolHandler.FormatArmyTransferFailureEcho("split_army", new Dictionary<string, string>
            {
                ["armyGuid"] = "697", ["tileIndex"] = (13 * 76 + 27).ToString()
            }, sView);
            Assert(splitEcho.Contains("LivePos=(29,13)") && splitEcho.Contains("ActiveMultiTurnGoTo=(30,13)") && splitEcho.Contains("DistFromLivePos=2"),
                $"FB#2 failure echo must include LivePos, per-unit MP, ActiveMultiTurnGoTo, and distance. Got: {splitEcho}");

            // (c) FB#3: ShouldContinueMoveArmySettlePoll stays patient for same-turn in-flight GoTo (5 polls), exits immediately on arrival/0MP/lock
            var movingArmy = new ArmyCompleteState
            {
                ArmyGuid = 694UL, TileIndex = 13 * 76 + 16, Column = 16, Row = 13, MovementSpeed = 4f,
                GoToDestinationTileIndex = 13 * 76 + 17, GoToDestinationTurn = 0,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 695UL, MovementRatio = 0.5f } }
            };
            int stable = 0;
            bool poll1 = Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 1, ref stable);
            bool poll2 = Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 2, ref stable);
            bool poll3 = Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 3, ref stable);
            bool poll4 = Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 4, ref stable);
            bool poll5 = Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 5, ref stable);
            Assert(poll1 && poll2 && poll3 && poll4 && !poll5 && stable == 5,
                $"FB#3 same-turn in-flight GoTo must poll patiently up to 5 unchanged polls (got {poll1},{poll2},{poll3},{poll4},{poll5}, stable={stable}).");

            movingArmy.TileIndex = 13 * 76 + 17; // arrived
            stable = 0;
            Assert(!Tools.SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(movingArmy, 13 * 76 + 17, 3, 13 * 76 + 16, 0.5f, 1, ref stable),
                "FB#3 settle poll must stop immediately on arrival.");

            // (d) Step D end_turn: ready status suppresses duplicates without rewriting rejected tickets.
            var endResp = new GameActionBatchResponse
            {
                EmpireIndex = 3, Turn = 1, TotalCommands = 1, SucceededCount = 0, FailedCount = 1, EmpireMarkedReady = false,
                Results = new List<GameActionResultDto>
                {
                    new() { ActionId = "end-t1", ActionType = "end_turn", OrderType = "OrderEmpireReady", Succeeded = false, OrderResponse = "Rejected" }
                }
            };
            var config = new ArenaMatchConfig();
            var barrier = new TurnBarrierStatusDto {Turn=1,BarrierEnabled=true,
                Config=new(){HoldTurnUntilLlmReady=true,SuppressNativeAiBrainOnLlmEmpires=true,
                    EnableTacticalBattles=config.EnableTacticalBattles,RequireManualBattles=config.RequireManualBattles,
                    LlmControlledEmpireIndices={3}},
                Empires={new(){EmpireIndex=3,IsAlive=true,IsLlmControlled=true}}};
            bool blocked=false;
            try { ArenaMatchRunner.ObserveClosedSeats(barrier,1,[3],config); }
            catch (InvalidDataException) { blocked=true; }
            Assert(blocked,"Missing readiness must not expose a stale player turn.");
            barrier.Empires[0].IsEngineReady=false;
            Assert(!ArenaMatchRunner.ObserveClosedSeats(barrier,1,[3],config).Contains(3),
                "Unconfirmed status cannot be observed as ready.");
            barrier.Empires[0].IsEngineReady=true;
            Assert(ArenaMatchRunner.ObserveClosedSeats(barrier,1,[3],config).Contains(3) &&
                   !endResp.Results[0].Succeeded && endResp.Results[0].OrderResponse == "Rejected" &&
                   endResp.SucceededCount == 0 && endResp.FailedCount == 1 && !endResp.EmpireMarkedReady,
                "Already-ready observation must suppress a duplicate and preserve the rejection.");
        });

        Run("178. Patrol #95 (FB#4-#8): FoW-Safe 7HexOutpostSum Immune to 32x Accumulation, Speed-Scaled Neolithic Thresholds, Pollution EndGameThreshold & Narrative CostModifier Expansion", () =>
        {
            // (a) FB#4: ExecuteMapHex computes 7HexOutpostSum from explored same-territory land neighbors, ignores 32x corrupted DTO field, omits water hexes
            var mView = BuildBaseEra1View();
            mView.Meta.WorldWidth = 76;
            mView.Meta.WorldHeight = 43;
            mView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 38, Name = "Terr38", OwnerEmpireIndex = 1, SettlementStatus = "BeingSettled", SettlementGuid = 827UL }
            };
            int tCenter = 11 * 76 + 25;
            int tEast = 11 * 76 + 26;
            int tWater = 15 * 76 + 27;
            mView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new()
                {
                    TileIndex = tCenter, Column = 25, Row = 11, TerritoryIndex = 38, MovementType = "Ground", NodeFlags = "Stoppable", IsWater = false,
                    BaseFims = new FimsDto { Food = 0, Industry = 2 },
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "E", TileIndex = tEast, Column = 26, Row = 11, IsExploitable = true },
                        new() { Direction = "W", TileIndex = 11 * 76 + 24, Column = 24, Row = 11 } // unexplored cloud!
                    }
                },
                new()
                {
                    TileIndex = tEast, Column = 26, Row = 11, TerritoryIndex = 38, MovementType = "Ground", NodeFlags = "Stoppable", IsWater = false,
                    BaseFims = new FimsDto { Food = 2, Industry = 1 },
                },
                new()
                {
                    TileIndex = tWater, Column = 27, Row = 15, TerritoryIndex = 38, MovementType = "ShallowWater", NodeFlags = "Stoppable", IsWater = true,
                    BaseFims = new FimsDto { Food = 1 },
                }
            };
            string hexOut = LiveMapDatabase.ExecuteMapHex(mView, null, null, null, territoryId: 38);
            Assert(hexOut.Contains("(25,11)") && hexOut.Contains("7HexOutpostSum:[F:+2, I:+3, +1 cloud]") &&
                   !hexOut.Contains("F:+128") && !hexOut.Contains("F:+161"),
                $"FB#4 map_hex must compute FoW-safe 7HexOutpostSum from explored neighbors (immune to 32x bug) and omit it on water hexes. Got:\n{hexOut}");
            string waterLine = hexOut.Split('\n').FirstOrDefault(l => l.Contains("(27,15)")) ?? string.Empty;
            Assert(!string.IsNullOrEmpty(waterLine) && !waterLine.Contains("7HexOutpostSum"),
                $"FB#4 shallow water hex (27,15) must NOT emit 7HexOutpostSum. Got: {waterLine}");

            // (b) FB#5: L1 digest & Ch.01 clarify speed-scaled Neolithic Star thresholds
            string l1DigestSrc = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindArena.CliHost/Prompts/PromptL1Digest.cs"));
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string ch01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            Assert(l1DigestSrc.Contains("scale with GameSpeed", StringComparison.OrdinalIgnoreCase) &&
                   ch01.Contains("GameSpeedMultiplier", StringComparison.OrdinalIgnoreCase) &&
                   ch01.Contains("EraStarsRequired", StringComparison.Ordinal) &&
                   ch01.Contains("thresholds", StringComparison.OrdinalIgnoreCase) &&
                   !ch01.Contains("3/5/3", StringComparison.Ordinal),
                "FB#5 L1 digest and Ch.01 must state that Neolithic Era Star thresholds scale with GameSpeed.");

            // (c) FB#6: End-game Pollution condition displays real 30000 EndGameThreshold instead of 300 notification lead delta
            var pView = BuildBaseEra1View();
            pView.Meta.EndGame = new EndGameStatusDto
            {
                ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new() { DefinitionName = "EndGameCondition_Pollution", TypeName = "Pollution", IsEnabled = true, ValueThreshold = 300f, ThresholdType = "Threshold" }
                },
                LastHumanStanding = new LastHumanStandingProgressDto
                {
                    SovereignMajorEmpireCount = 4, TotalMajorEmpireCount = 4,
                    PollutionTriggerEnabled = true, GlobalPollutionStock = 0f, GlobalPollutionThreshold = 30000f
                }
            };
            var (pPrompt, _) = TurnPromptAssembler.Assemble(pView, manuals, null, null, 0);
            string rulesLine = pPrompt.Split('\n').FirstOrDefault(l => l.Contains("End-Game Rules (engine truth)")) ?? string.Empty;
            string panelBlock = EnginePanelInspector.FormatEndGameStatusLine(pView);
            Assert(rulesLine.Contains("Pollution(EndGameThreshold=30000)") && !rulesLine.Contains("Threshold=300)") &&
                   panelBlock.Contains("Pollution(EndGameThreshold=30000)") && !panelBlock.Contains("Threshold=300)"),
                $"FB#6 Pollution condition must agree with GlobalPollution=0/30000 (not 300). rulesLine={rulesLine}\npanel={panelBlock}");

            // (d) FB#7 & FB#8: Narrative Event 854/855 CostModifier_NarrativeEvent_Technology04 & Effect_EmpireBonus_PrehistoricalFoodBonus expand cleanly!
            string? techModDesc = OfficialEnglishLocalization.ResolveOfficialDescription("ResearchCostModifier_NarrativeEvent_Technology04", 300);
            string? foodBonusDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Effect_EmpireBonus_PrehistoricalFoodBonus", 300);
            Assert(!string.IsNullOrWhiteSpace(techModDesc) && techModDesc.Contains("-25%") &&
                   techModDesc.Contains("Domestication", StringComparison.OrdinalIgnoreCase) &&
                   techModDesc.Contains("Technology_Era1_02", StringComparison.OrdinalIgnoreCase),
                $"FB#7/FB#8 ResearchCostModifier_NarrativeEvent_Technology04 must decode to -25% Research Cost on Domestication (Technology_Era1_02). Got: '{techModDesc}'");
            Assert(!string.IsNullOrWhiteSpace(foodBonusDesc) && foodBonusDesc.Contains("+2") &&
                   foodBonusDesc.Contains("Food", StringComparison.OrdinalIgnoreCase),
                $"FB#7/FB#8 Effect_EmpireBonus_PrehistoricalFoodBonus must decode to +2 Food on Settlements. Got: '{foodBonusDesc}'");

            var evView = BuildBaseEra1View();
            evView.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 854UL, DefinitionName = "NarrativeEvent_Regular222", Title = "Seed of an Idea",
                Choices = new List<NarrativeChoiceDto>
                {
                    new() { ChoiceIndex = 0, Title = "Plant", IsAvailable = true, EffectLines = new List<string> { "CostModifier:ResearchCostModifier_NarrativeEvent_Technology04" } },
                    new() { ChoiceIndex = 1, Title = "Grind", IsAvailable = true, EffectLines = new List<string> { "Descriptor:Effect_EmpireBonus_PrehistoricalFoodBonus" } }
                }
            });
            var evDecisions = MandatoryDecisionService.EvaluateAll(evView);
            string evLine = evDecisions.FirstOrDefault()?.ShortPromptLine ?? string.Empty;
            Assert(evLine.Contains("-25%") && evLine.Contains("Domestication") && evLine.Contains("+2"),
                $"FB#7/FB#8 MandatoryDecisionService must expand both Event 854 choices with human-readable effects. Got: {evLine}");

            // (e) FB#9 & FB#10: SettleInfluenceCost scaling docs, InfBuyout label on build catalog, and real AssignmentPolicy name in cities panel
            string ch02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(l1DigestSrc.Contains("scales live with owned territories/Cities", StringComparison.OrdinalIgnoreCase) &&
                   ch02.Contains("scales dynamically with your current owned territories/Cities", StringComparison.OrdinalIgnoreCase),
                "FB#9 L1 digest and Ch.02 must document dynamic SettleInfluenceCost scaling.");

            var cView = BuildBaseEra1View();
            cView.Settlements[0].PopulationAssignmentPolicyName = "PopulationAssignmentPolicy_Balanced";
            cView.Settlements[0].WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" };
            cView.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 2, MaxSlots = 4, GainPerPopulation = 6 }
            };
            cView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension",
                    IsAvailable = true, ProductionCost = 24f, ExactTurnsToBuild = 2, InfluenceTotalCost = 46f, CanBeBoughtOutWithInfluence = true,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 15 * 76 + 21, Column = 21, Row = 15, TerritoryIndex = 3, RawTileFims = new FimsDto { Food = 2 } }
                    }
                }
            };
            string citiesPanelOut = EnginePanelInspector.InspectPanel(cView, "cities", null);
            Assert(citiesPanelOut.Contains("InfTotal=`46`(InfBuyout)", StringComparison.Ordinal) &&
                   citiesPanelOut.Contains("AssignmentPolicy=`Balanced policy (Food > Industry > Money > Science)`", StringComparison.Ordinal) &&
                   !citiesPanelOut.Contains("AssignmentPolicy=`Expert (", StringComparison.Ordinal),
                $"FB#10 cities panel must label InfTotal as (InfBuyout) and use real PopulationAssignmentPolicyName instead of hardcoded Expert. Got:\n{citiesPanelOut}");
        });
    }
}
