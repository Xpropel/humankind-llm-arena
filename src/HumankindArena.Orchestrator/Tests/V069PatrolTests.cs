using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunV069PatrolTests(Action<string, Action> Run)
    {
        Run("297. V069 Patrol #144 (FB#6): Already-Refused Incoming Demand (DemandRefused) Reconciled Across [L2.1], [L2.9], Diplomacy Panel, Notifications & Validator", () =>
        {
            // Exact Match 6 Turn 28 Empire 1 (Maya) snapshot:
            // E2 BorderFriction Demand#0 retains Status=Valid in engine while BOTH RefuseDemands and AcceptDemands return DemandRefused!
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.9";
            view.Meta.Turn = 28;
            view.Meta.EmpireIndex = 1;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 38, Name = "Proxima Centauri", OwnerEmpireIndex = 1 }
            };
            var rel2 = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Olmecs",
                OtherFactionName = "Civilization_Era1_OlmecCivilization",
                OtherEraIndex = 1,
                DiplomaticState = "Peace",
                TurnWhenStateBegun = 14,
                MyWarSupport = 45f,
                TheirWarSupport = 60f,
                ActiveAgreements = "Skirmish, LuxuryTrade, ClosedBorder, ShareMaps",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "DeclareSurpriseWar", IsAvailable = true, CanAfford = true, FailureFlags = "None", DestinationState = "War" },
                    new() { Action = "RefuseDemands", IsAvailable = false, CanAfford = true, FailureFlags = "DemandRefused", DestinationState = "Peace" },
                    new() { Action = "AcceptDemands", IsAvailable = false, CanAfford = true, FailureFlags = "DemandRefused", DestinationState = "Peace" },
                    new() { Action = "StallForTime", IsAvailable = false, CanAfford = true, FailureFlags = "WrongTreatyStatus", DestinationState = "Peace" },
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "OtherHasDemand", DestinationState = "Peace" }
                }
            };
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel2 };
            view.Diplomacy.Demands = new List<DemandDto>
            {
                new()
                {
                    Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1,
                    GrievanceType = "BorderFriction", Status = "Valid",
                    TargetTerritoryIndex = 38, TargetGainType = "Territory",
                    WarScoreCost = 10f, TurnCreated = 26
                }
            };
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    Turn = 28,
                    IsNewThisTurn = true,
                    DataType = "DemandsReceivedNotificationData",
                    Category = "DemandsReceived",
                    Fields = new Dictionary<string, string> { ["OtherEmpireIndex"] = "2" }
                }
            };

            // (a) [L2.1] multi-turn deferrable notices omit already-refused demand with 0 response actions left
            var deferNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view);
            Assert(!deferNotices.Any(n => n.Contains("AcceptDemands", StringComparison.Ordinal) || n.Contains("RefuseDemands", StringComparison.Ordinal)),
                $"FB#6: [L2.1] must NOT prompt AcceptDemands/RefuseDemands when Demand#0 is already refused (DemandRefused). Got: {string.Join(" | ", deferNotices)}");

            // (b) [L2.9] prompt & view_panel(diplomacy) show ALREADY REFUSED (DemandRefused) and never tell model to call RefuseDemands/AcceptDemands
            var (prompt28, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dipPanel28 = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(prompt28.Contains("ALREADY REFUSED (`DemandRefused`)", StringComparison.Ordinal) &&
                   prompt28.Contains("neither `RefuseDemands` nor `AcceptDemands` is callable again", StringComparison.Ordinal) &&
                   prompt28.Contains("Treaty Lock (`PendingDemand` — Already Refused)", StringComparison.Ordinal) &&
                   !prompt28.Contains("respond via `diplomacy(empireId=2, action=\"AcceptDemands\" | \"RefuseDemands\")`", StringComparison.Ordinal) &&
                   dipPanel28.Contains("ALREADY REFUSED (`DemandRefused`)", StringComparison.Ordinal) &&
                   dipPanel28.Contains("neither `RefuseDemands` nor `AcceptDemands` is callable again", StringComparison.Ordinal),
                $"FB#6: [L2.9] & diplomacy panel must reconcile already-refused Demand#0 without instructing AcceptDemands/RefuseDemands.\nDipPanel:\n{dipPanel28}");

            // (c) Validator explains DemandRefused clearly when model retries RefuseDemands or AcceptDemands
            string? refErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "ref_fb6",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "RefuseDemands" }
            }, view);
            Assert(refErr != null &&
                   refErr.Contains("DemandRefused", StringComparison.Ordinal) &&
                   refErr.Contains("ALREADY refused Empire #2's active Demand", StringComparison.Ordinal) &&
                   refErr.Contains("casus belli", StringComparison.Ordinal),
                $"FB#6: validator must explain DemandRefused cleanly. Got: {refErr}");

            // (d) If a future state locks RefuseDemands with DemandRefused while AcceptDemands remains IsAvailable=true, surface ONLY AcceptDemands
            rel2.AvailableActions.First(a => a.Action == "AcceptDemands").IsAvailable = true;
            rel2.AvailableActions.First(a => a.Action == "AcceptDemands").FailureFlags = "None";
            var partialNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view);
            string partialPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(partialNotices.Any(n => n.Contains("action=\"AcceptDemands\"", StringComparison.Ordinal) && !n.Contains("\"AcceptDemands\" | \"RefuseDemands\"", StringComparison.Ordinal)) &&
                   partialPanel.Contains("only `AcceptDemands` (yield) remains callable", StringComparison.Ordinal),
                $"FB#6: partial-refused state (AcceptDemands=true, RefuseDemands=DemandRefused) must offer only AcceptDemands. Got:\n{partialPanel}");

            // (e) Unanswered T27 demand (both AcceptDemands & RefuseDemands IsAvailable=true) preserves normal actionable prompt
            rel2.AvailableActions.First(a => a.Action == "RefuseDemands").IsAvailable = true;
            rel2.AvailableActions.First(a => a.Action == "RefuseDemands").FailureFlags = "None";
            rel2.AvailableActions.First(a => a.Action == "StallForTime").IsAvailable = true;
            rel2.AvailableActions.First(a => a.Action == "StallForTime").FailureFlags = "None";
            var t27Notices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view);
            string t27Panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(t27Notices.Any(n => n.Contains("action=\"AcceptDemands\" | \"RefuseDemands\"", StringComparison.Ordinal)) &&
                   t27Panel.Contains("[INCOMING DEMAND from Empire #2]", StringComparison.Ordinal) &&
                   !t27Panel.Contains("ALREADY REFUSED", StringComparison.Ordinal),
                $"FB#6: normal unanswered incoming demand must retain AcceptDemands/RefuseDemands guidance.");
        });

        Run("298. V069 Patrol #144 (FB#7): city_admin Dynamically Mounts for Any Own City With Policy Surface (op='policy' Always Legal in IL) Without Breaking Camp-Only or Legacy v0.5.0 Pruning", () =>
        {
            // (a) Exact Match 6 Turn 28 Empire 3 (Babylon) snapshot: 1 City, all action ops locked, policy=Balanced policy
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.9";
            view.Meta.Turn = 28;
            view.Meta.EmpireIndex = 3;
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 916UL,
                    Name = "Babylon",
                    Status = "City",
                    IsCapital = true,
                    Population = 8,
                    PopulationAssignmentPolicyName = "PopulationAssignmentPolicy_Balanced",
                    WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" },
                    ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = false, FailureFlags = "ActionLocked" },
                    BanishAction = new SettlementActionDto { ActionName = "Banish", IsAvailable = false, FailureFlags = "ActionLocked" },
                    SacrificeAction = new SettlementActionDto { ActionName = "Sacrifice", IsAvailable = false, FailureFlags = "CannotBuildRequiredDistrict" },
                    SettlementActionSummaries = new List<SettlementActionSummaryDto>
                    {
                        new() { OperationName = "procession", IsAvailable = false, CanDoNow = false, FailureFlags = "ActionLocked" },
                        new() { OperationName = "inquisition", IsAvailable = false, CanDoNow = false, FailureFlags = "ActionLocked" },
                        new() { OperationName = "banish", IsAvailable = false, CanDoNow = false, FailureFlags = "ActionLocked" },
                        new() { OperationName = "sacrifice", IsAvailable = false, CanDoNow = false, FailureFlags = "CannotBuildRequiredDistrict" },
                        new() { OperationName = "change_capital", IsAvailable = false, CanDoNow = false, FailureFlags = "SettlementIsCapital" },
                        new() { OperationName = "policy", ItemName = "PopulationAssignmentPolicy_Balanced", IsAvailable = false, CanDoNow = false }
                    }
                }
            };

            var (availCity, reasonCity) = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_admin", view);
            var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(availCity && reasonCity == "HasCityAdminPolicy" && palette.ActiveToolNames.Contains("city_admin"),
                $"FB#7: own City with policy surface must mount city_admin (`HasCityAdminPolicy`). Got avail={availCity}, reason={reasonCity}");

            // (b) Camp-only empire (Status=Camp, 0 Cities) does NOT mount city_admin via policy (IL requires SettlementStatus==City)
            view.Settlements[0].Status = "Camp";
            var (availCamp, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_admin", view);
            Assert(!availCamp,
                $"FB#7: Camp-only empire (0 Cities) must NOT mount city_admin via op='policy' (ValidateOrderSetAssignmentPolicyDefinition requires City).");

            // (c) Legacy v0.5.0 baseline Era 1 fixture (no Batch 2 policy fields) keeps city_admin pruned (Test #27 parity)
            var legacy = BuildBaseEra1View();
            legacy.Meta.BridgeVersion = "0.5.0";
            var (availLegacy, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_admin", legacy);
            Assert(!availLegacy,
                $"FB#7: legacy v0.5.0 fixture without Batch 2 policy surface must keep city_admin pruned.");
        });

        Run("299. V069 Patrol #145 (FB#8 & FB#9): Zero-Step Partial-MP Non-Harbor Embarkation Explanation in move_army/map_route + StallForTime/ActiveDemands Already-Refused Cleanup", () =>
        {
            // (a) FB#8: Exact Match 6 Turn 29 Empire 3 Army 703 @(72,24) Land -> (73,24) CoastalWater with MP=2.0/4.0 (50%)
            const int W = 76;
            int Idx(int c, int r) => r * W + c;

            EmpireCompleteHumanView MakeT29View(int goToTile)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 29;
                v.Meta.EmpireIndex = 3;
                v.Meta.WorldWidth = W;
                v.Meta.WorldHeight = 43;
                v.Military.OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 703UL, OwnerEmpireIndex = 3, Column = 72, Row = 24, TileIndex = Idx(72, 24),
                        TerritoryIndex = 46, MovementSpeed = 4f, CombatStrength = 39f,
                        IsOnWater = false, CanMoveOnWater = true, CanLostAtSea = true,
                        GoToDestinationTileIndex = goToTile,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 704UL, MovementRatio = 0.5f, LandSpeed = 4f, NavalSpeed = 2f }
                        }
                    }
                };
                v.Map.ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = Idx(72, 24), Column = 72, Row = 24, TerritoryIndex = 46, IsWater = false, MovementType = "Ground", MovementCost = 1f, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                    new() { TileIndex = Idx(73, 24), Column = 73, Row = 24, TerritoryIndex = 46, IsWater = true, MovementType = "ShallowWater", MovementCost = 1f, TerrainType = "TerrainType_CoastalWater", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
                };
                return v;
            }

            var before = MakeT29View(-1);
            var after = MakeT29View(Idx(73, 24));
            (bool Ok, string Message) CheckDisplacement() => SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto
                {
                    ActionId = "mv_fb8",
                    ActionType = "move_army",
                    Parameters = new Dictionary<string, string>
                    {
                        ["armyGuid"] = "703",
                        ["tileIndex"] = Idx(73, 24).ToString()
                    }
                },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                before,
                after);
            // A listed destination without the activity flag is not evidence of an accepted route.
            var unknown = CheckDisplacement();
            Assert(unknown.Message.Contains("GoTo status unknown") && !unknown.Message.Contains("queued") &&
                   !unknown.Message.Contains("full-turn MP"), "FB#8: unknown activity must not imply a queued crossing.");
            var arriving = after.Military.OwnArmies[0];
            arriving.OwnCondition ??= new();
            arriving.OwnCondition.HasGoToAction = false;
            var inactive = CheckDisplacement();
            Assert(inactive.Message.Contains("GoTo off") && !inactive.Message.Contains("queued") &&
                   !inactive.Message.Contains("full-turn MP"), "FB#8: an inactive destination must not imply a queued crossing.");
            arriving.OwnCondition.HasGoToAction = true;
            var (okMove, moveMsg) = CheckDisplacement();
            Assert(okMove &&
                   moveMsg.Contains("non-Harbor Land->Water embarkation requires full-turn MP", StringComparison.Ordinal) &&
                   moveMsg.Contains("2.0/4.0", StringComparison.Ordinal) &&
                   moveMsg.Contains("not a `cancel_move` bug", StringComparison.Ordinal),
                $"FB#8: move_army zero-step partial-MP embarkation must explain non-Harbor full-turn MP rule. Got: {moveMsg}");

            // map_route [Embark:FullTurnMP] step annotation & estimation note
            var routeOut = LiveMapDatabase.FormatRoutePreview(before, before.Military.OwnArmies[0], 73, 24, new RoutePreviewResponseDto
            {
                Succeeded = true, ArmyGuid = 703UL, OriginTileIndex = Idx(72, 24), TargetTileIndex = Idx(73, 24),
                TotalSteps = 1, TurnsRequired = 2,
                Steps = new List<RouteStepDto>
                {
                    new() { StepIndex = 1, TileIndex = Idx(73, 24), Column = 73, Row = 24, TurnIndex = 2, EnterCostMp = 1f, RemainingMpAfter = 0f, IsEmbarkation = true, IsExplored = true }
                }
            });
            Assert(routeOut.Contains("[Embark:FullTurnMP]", StringComparison.Ordinal) &&
                   routeOut.Contains("cannot execute mid-turn on partial MP", StringComparison.Ordinal),
                $"FB#8: map_route must mark embarkation steps with [Embark:FullTurnMP] and explain partial-MP deferral. Got:\n{routeOut}");

            // (b) FB#9: T30 E1 already-refused Demand#0 — zero StallForTime residue in [L2.1]/[L2.9]/diplomacy panel,
            // Active Demands tagged ALREADY REFUSED, and StallForTime validator echoes DemandRefused cause!
            var v30 = BuildBaseEra1View();
            v30.Meta.BridgeVersion = "0.6.9";
            v30.Meta.Turn = 30;
            v30.Meta.EmpireIndex = 1;
            v30.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Olmecs", DiplomaticState = "Peace", TurnWhenStateBegun = 14,
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "RefuseDemands", IsAvailable = false, FailureFlags = "DemandRefused" },
                        new() { Action = "AcceptDemands", IsAvailable = false, FailureFlags = "DemandRefused" },
                        new() { Action = "StallForTime", IsAvailable = false, FailureFlags = "WrongTreatyStatus" }
                    }
                }
            };
            v30.Diplomacy.Demands = new List<DemandDto>
            {
                new() { Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "BorderFriction", Status = "Valid", TargetTerritoryIndex = 38, TargetGainType = "Territory", WarScoreCost = 10f, TurnCreated = 26 }
            };
            var (p30, _) = TurnPromptAssembler.Assemble(v30, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dip30 = EnginePanelInspector.InspectPanel(v30, "diplomacy", "2");
            string? stallErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "st_fb9",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "StallForTime" }
            }, v30);
            Assert(!dip30.Contains("StallForTime", StringComparison.Ordinal) &&
                   dip30.Contains("Status=`Refused` (engine raw=`Valid`; historical casus belli, non-actionable)", StringComparison.Ordinal) &&
                   dip30.Contains("**[ALREADY REFUSED — `DemandRefused`; no response action callable]**", StringComparison.Ordinal) &&
                   p30.Contains("Status=`Refused` (engine raw=`Valid`; historical casus belli, non-actionable), **ALREADY REFUSED (`DemandRefused`)**", StringComparison.Ordinal) &&
                   stallErr != null && stallErr.Contains("ALREADY refused Empire #2's active Demand", StringComparison.Ordinal),
                $"FB#9: T30 E1 refused demand must leave zero StallForTime prompt residue, label Refused (historical casus belli), and explain StallForTime refusal cause.\nDip:\n{dip30}\nErr:{stallErr}");
        });

        Run("300. V069 Patrol #146 (FB#10): ScienceMode & IndustryMode Diverted Yield Reporting Never Prints Bogus +0.0/t When Engine Zeroes City Net Yield", () =>
        {
            // (a) Exact Match 6 Turn 31 Empire 3 Babylon ScienceMode activation:
            // Before: Ind=+85.28, Money=+47.0, Sci=+78.0; After: Ind=0.0 (engine zeroes City.IndustryNet), Money=+47.0, Sci=+210.3
            var sBefore = BuildBaseEra1View();
            sBefore.EraAndCulture.AffinityOrientation = "Scientist";
            sBefore.Economy.ResearchNet = 78.0f;
            sBefore.Economy.MoneyNet = 43.0f;
            sBefore.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 916UL, Name = "Babylon", Status = "City",
                    ScienceModeActive = false, CityFlags = "None",
                    Yields = new FimsDto { Industry = 85.28f, Money = 47.0f, Science = 78.0f }
                }
            };
            var sAfter = BuildBaseEra1View();
            sAfter.EraAndCulture.AffinityOrientation = "Scientist";
            sAfter.Economy.ResearchNet = 210.3f;
            sAfter.Economy.MoneyNet = -4.0f;
            sAfter.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 916UL, Name = "Babylon", Status = "City",
                    ScienceModeActive = true, CityFlags = "ScienceMode",
                    Yields = new FimsDto { Industry = 0.0f, Money = 47.0f, Science = 210.3f }
                }
            };
            var sciCmd = new GameActionCommandDto
            {
                ActionId = "aff_fb10_sci",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "scientist_science_mode", ["settlementGuid"] = "916" }
            };
            var (okSci, sciMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(3, sciCmd, new GameActionResultDto { Succeeded = true }, sBefore, sAfter);
            Assert(okSci &&
                   sciMsg.Contains("Sci=`+78.0 -> +210.3/t`", StringComparison.Ordinal) &&
                   sciMsg.Contains("Ind=`0.0/t` to Queue (`+85.28/t` diverted->Sci)", StringComparison.Ordinal) &&
                   sciMsg.Contains("Money=`0.0/t` to Empire (`+47.0/t` diverted->Sci)", StringComparison.Ordinal) &&
                   !sciMsg.Contains("+0.0/t` diverted->Sci", StringComparison.Ordinal),
                $"FB#10: ScienceMode activation must report pre-conversion diverted Industry (+85.28/t), never +0.0/t. Got: {sciMsg}");

            // Ongoing turn [L2.4] and cities panel when engine zeroes live Yields.Industry under ScienceMode
            var (sciPrompt, _) = TurnPromptAssembler.Assemble(sAfter, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string sciCities = EnginePanelInspector.InspectPanel(sAfter, "cities", "916");
            Assert(sciPrompt.Contains("100% diverted->Sci; engine zeroes live `IndustryNet`", StringComparison.Ordinal) &&
                   !sciPrompt.Contains("`+0.0` diverted->Sci", StringComparison.Ordinal) &&
                   sciCities.Contains("100% diverted->Sci; engine zeroes live `IndustryNet`", StringComparison.Ordinal) &&
                   !sciCities.Contains("`+0.0` diverted->Sci", StringComparison.Ordinal),
                $"FB#10: [L2.4] and cities panel must never print bogus `+0.0` diverted->Sci when engine zeroes IndustryNet.\nCities:\n{sciCities}");

            // (b) Symmetric builder_industry_mode fallback when engine zeroes after.Yields.Science
            var bBefore = BuildBaseEra1View();
            bBefore.EraAndCulture.AffinityOrientation = "Builder";
            bBefore.Economy.ResearchNet = 120.0f;
            bBefore.Economy.MoneyNet = 80.0f;
            bBefore.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815UL, Name = "Memphis", Status = "City",
                    IndustryModeActive = false, CityFlags = "None",
                    Yields = new FimsDto { Industry = 90.0f, Science = 65.5f, Money = 32.0f }
                }
            };
            var bAfter = BuildBaseEra1View();
            bAfter.EraAndCulture.AffinityOrientation = "Builder";
            bAfter.Economy.ResearchNet = 54.5f;
            bAfter.Economy.MoneyNet = 48.0f;
            bAfter.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815UL, Name = "Memphis", Status = "City",
                    IndustryModeActive = true, CityFlags = "IndustryMode",
                    Yields = new FimsDto { Industry = 187.5f, Science = 0.0f, Money = 32.0f }
                }
            };
            var indCmd = new GameActionCommandDto
            {
                ActionId = "aff_fb10_ind",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "815" }
            };
            var (okInd, indMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, indCmd, new GameActionResultDto { Succeeded = true }, bBefore, bAfter);
            string indCities = EnginePanelInspector.InspectPanel(bAfter, "cities", "815");
            Assert(okInd &&
                   indMsg.Contains("Sci=`0.0/t` to Empire (`+65.5/t` diverted->Ind)", StringComparison.Ordinal) &&
                   !indMsg.Contains("+0.0/t` diverted->Ind", StringComparison.Ordinal) &&
                   indCities.Contains("100% diverted->Ind; engine zeroes live `ScienceNet`", StringComparison.Ordinal) &&
                   !indCities.Contains("`+0.0` diverted->Ind", StringComparison.Ordinal),
                $"FB#10: IndustryMode activation/panel must symmetrically avoid bogus +0.0/t diverted->Ind. Got:\n{indMsg}\n{indCities}");
        });

        Run("301. V069 Patrol #147 (FB#11): RefuseDemands/AcceptDemands/WithdrawDemands Diff Enumerates Affected Demand#IDs & Status Transitions + Already-Refused Historical Casus Belli Labeling", () =>
        {
            // Exact Match 6 Turn 34 Empire 1 vs Empire 2 4-demand bilateral crisis bundle:
            // E2 added Demand#2 & Demand#3 on T33, re-opening the bundle with older T26 Demand#0 & T30 Demand#1!
            EmpireCompleteHumanView MakeCrisisView(bool refused, bool includeAll4 = true)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 34;
                v.Meta.EmpireIndex = 1;
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherEmpireName = "Mauryans", DiplomaticState = "Peace", TurnWhenStateBegun = 14,
                        MyWarSupport = refused ? 52f : 52f, TheirWarSupport = refused ? 100f : 90f,
                        ActiveAgreements = "Skirmish, LuxuryTrade, ClosedBorder, ShareMaps",
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new() { Action = "RefuseDemands", IsAvailable = !refused, FailureFlags = refused ? "DemandRefused" : "None" },
                            new() { Action = "AcceptDemands", IsAvailable = !refused, FailureFlags = refused ? "DemandRefused" : "None" },
                            new() { Action = "StallForTime", IsAvailable = !refused, FailureFlags = refused ? "WrongTreatyStatus" : "None" }
                        }
                    }
                };
                if (includeAll4)
                {
                    v.Diplomacy.Demands = new List<DemandDto>
                    {
                        new() { Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "BorderFriction", Status = "Valid", TargetTerritoryIndex = 38, TargetGainType = "Territory", WarScoreCost = 10f, TurnCreated = 26 },
                        new() { Index = 1, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "Trespassing", Status = "Valid", TargetGainType = "Money", MoneyValue = 400f, WarScoreCost = 10f, TurnCreated = 30 },
                        new() { Index = 2, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "RefusedMyAgreement", Status = "Valid", TargetGainType = "DiplomaticAction", TargetGainParamName = "ForceSignCulturalAgreement", WarScoreCost = 10f, TurnCreated = 33 },
                        new() { Index = 3, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "UnderMyInfluence", Status = "Valid", TargetTerritoryIndex = 33, TargetGainType = "Territory", WarScoreCost = 10f, TurnCreated = 33 }
                    };
                }
                return v;
            }

            var beforeRefuse = MakeCrisisView(refused: false);
            var afterRefuse = MakeCrisisView(refused: true);

            // (a) Multi-demand active bundle explains HUMANKIND's single bilateral crisis grouping in [L2.9]/panel
            string openDip = EnginePanelInspector.InspectPanel(beforeRefuse, "diplomacy", "2");
            Assert(openDip.Contains("Bilateral Crisis Bundle", StringComparison.Ordinal) &&
                   openDip.Contains("groups all `4` active demands from Empire #2 into ONE crisis", StringComparison.Ordinal),
                $"FB#11: multi-demand active bundle must explain bilateral crisis grouping. Got:\n{openDip}");

            // (b) RefuseDemands diff enumerates all 4 affected Demand#IDs, prior->resulting status, and WarSupport shift
            var (okRef, refMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "ref_fb11", ActionType = "diplomatic_action", Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "RefuseDemands" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeRefuse, afterRefuse);
            Assert(okRef &&
                   refMsg.Contains("DemandsRefused(4)=[Demand#0(BorderFriction, Created=T26", StringComparison.Ordinal) &&
                   refMsg.Contains("Demand#1(Trespassing, Created=T30", StringComparison.Ordinal) &&
                   refMsg.Contains("Demand#2(RefusedMyAgreement, Created=T33", StringComparison.Ordinal) &&
                   refMsg.Contains("Demand#3(UnderMyInfluence, Created=T33", StringComparison.Ordinal) &&
                   refMsg.Contains("CrisisStatus: `Available -> DemandRefused", StringComparison.Ordinal) &&
                   refMsg.Contains("WarSupport(E2): Mine=`52 -> 52`, Theirs=`90 -> 100`", StringComparison.Ordinal),
                $"FB#11: RefuseDemands diff must enumerate all affected Demand#IDs and status transition. Got: {refMsg}");

            // (c) Post-refusal [L2.9] & diplomacy panel label already-refused rows as Status=Refused (historical casus belli, non-actionable) — NOT bare Status=Valid!
            var (pAfter, _) = TurnPromptAssembler.Assemble(afterRefuse, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string dipAfter = EnginePanelInspector.InspectPanel(afterRefuse, "diplomacy", "2");
            Assert(dipAfter.Contains("Status=`Refused` [engine raw=`Valid`; historical casus belli, non-actionable]", StringComparison.Ordinal) &&
                   pAfter.Contains("Status=`Refused` (engine raw=`Valid`; historical casus belli, non-actionable)", StringComparison.Ordinal) &&
                   !dipAfter.Contains("(`Valid`,", StringComparison.Ordinal),
                $"FB#11: post-refusal rows must label Status=Refused (historical casus belli, non-actionable) instead of bare Valid.\nDip:\n{dipAfter}");

            // (d) AcceptDemands diff enumerates cleared Demand#IDs
            var afterAccept = MakeCrisisView(refused: true, includeAll4: false);
            var (okAcc, accMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "acc_fb11", ActionType = "diplomatic_action", Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "AcceptDemands" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeRefuse, afterAccept);
            Assert(okAcc &&
                   accMsg.Contains("DemandsAccepted(4)=[Demand#0(BorderFriction", StringComparison.Ordinal) &&
                   accMsg.Contains("CrisisStatus: `Valid -> Accepted/Conceded`", StringComparison.Ordinal) &&
                   accMsg.Contains("Remaining=0", StringComparison.Ordinal),
                $"FB#11: AcceptDemands diff must enumerate cleared Demand#IDs. Got: {accMsg}");
        });

        Run("302. V069 Patrol #152 (FB#12): CulturalOsmosisEventTriggered Notification With AcceptFailureFlags=Undefined Aligns With Live [L2.1] HARD LOCK", () =>
        {
            // Exact Match 6 Turn 48 Empire 1 (Maya) snapshot:
            // Engine sets AcceptFailureFlags=Undefined (enum 0 = no failure flags) on REAL actionable CivicsShakedown!
            EmpireCompleteHumanView MakeOsmosisView(bool hasActiveOsmosis)
            {
                var v = BuildBaseEra1View();
                v.Meta.BridgeVersion = "0.6.9";
                v.Meta.Turn = 48;
                v.Meta.EmpireIndex = 1;
                v.EraAndCulture.CurrentEraIndex = 2;
                v.EraAndCulture.CurrentFactionName = "Civilization_Era2_MayaCivilization";
                v.Settlements[0].SettlementGuid = 815;
                v.Settlements[0].Name = "Memphis";
                v.Settlements[0].MainTerritoryIndex = 34;
                v.Settlements[0].Column = 47;
                v.Settlements[0].Row = 14;
                v.CultureAndCivics.ActiveOsmosisEvents = hasActiveOsmosis
                    ? new List<CulturalOsmosisDto>
                    {
                        new()
                        {
                            PoolAllocationIndex = 1,
                            TerritoryIndex = -1,
                            InfluencerEmpireIndex = 2,
                            OsmosisType = "CivicsShakedown",
                            Details = "Item=Civics_Religion02, Choice=Civics_Religion02_Choice01, AcceptCost=0, DiscardCost=0"
                        }
                    }
                    : new List<CulturalOsmosisDto>();
                v.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
                {
                    new()
                    {
                        NotificationId = 172,
                        Turn = 48,
                        IsNewThisTurn = true,
                        Category = "CulturalOsmosisEventTriggered",
                        Summary = "CulturalOsmosisEventTriggered [CulturalOsmosisEventInfo={SettlementSimulationEntityGUID=815, EventType=CivicsShakedown, ItemName=Civics_Religion02, ProposingEmpireIndex=2, ReceivingEmpireIndex=1, SpyingOsmosis=False, AcceptMoneyCost=0, AcceptFailureFlags=Undefined}, WorldPosition=(47,14#1111)]"
                    }
                };
                return v;
            }

            // (a) Active actionable CivicsShakedown with AcceptFailureFlags=Undefined must match [L2.1] HARD LOCK and NEVER say "no pending resolve_event"
            var pendingView = MakeOsmosisView(hasActiveOsmosis: true);
            var (pendingPrompt, _) = TurnPromptAssembler.Assemble(pendingView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(pendingPrompt.Contains("[HARD LOCK | Cultural Osmosis]", StringComparison.Ordinal) &&
                   pendingPrompt.Contains("PENDING CULTURAL OSMOSIS (`eventId=\"osmosis:0\"`)", StringComparison.Ordinal) &&
                   pendingPrompt.Contains("resolve_event(eventId=\"osmosis:0\", choice=\"purchase\" | \"discard\")", StringComparison.Ordinal) &&
                   !pendingPrompt.Contains("no pending `resolve_event` popup choice is required", StringComparison.Ordinal) &&
                   !pendingPrompt.Contains("Informational Scientific/Cultural Osmosis notice", StringComparison.Ordinal),
                $"FB#12(a): pending actionable CivicsShakedown with AcceptFailureFlags=Undefined must mirror [L2.1] HARD LOCK without false informational suffix.");

            // (b) Once resolved (ActiveOsmosisEvents empty), the exact same T48 notification cleanly reports already-resolved informational status
            var resolvedView = MakeOsmosisView(hasActiveOsmosis: false);
            var (resolvedPrompt, _) = TurnPromptAssembler.Assemble(resolvedView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!resolvedPrompt.Contains("PENDING CULTURAL OSMOSIS", StringComparison.Ordinal) &&
                   resolvedPrompt.Contains("Informational Scientific/Cultural Osmosis notice — already resolved or no matching pending `resolve_event` popup choice currently remains", StringComparison.Ordinal),
                $"FB#12(b): resolved osmosis notification must switch to already-resolved informational note.");

            // (c) Passive empire-less osmosis (ProposingEmpireIndex=-1) AND outbound notice targeting another empire stay informational even while another osmosis is pending
            pendingView.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 173,
                Turn = 48,
                IsNewThisTurn = true,
                Category = "CulturalOsmosisEventTriggered",
                Summary = "CulturalOsmosisEventTriggered [ProposingEmpireIndex=-1, AcceptFailureFlags=Undefined]"
            });
            pendingView.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 174,
                Turn = 48,
                IsNewThisTurn = true,
                Category = "CulturalOsmosisEventTriggered",
                Summary = "CulturalOsmosisEventTriggered [CulturalOsmosisEventInfo={EventType=CivicsShakedown, ItemName=Civics_Religion02, ProposingEmpireIndex=1, ReceivingEmpireIndex=2, AcceptFailureFlags=Undefined}]"
            });
            var (mixedPrompt, _) = TurnPromptAssembler.Assemble(pendingView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(mixedPrompt.Contains("PENDING CULTURAL OSMOSIS (`eventId=\"osmosis:0\"`)", StringComparison.Ordinal) &&
                   mixedPrompt.Contains("Informational Scientific/Cultural Osmosis notice — no pending `resolve_event` popup choice is required", StringComparison.Ordinal) &&
                   mixedPrompt.Contains("Informational Cultural Osmosis notice targeting Empire #2 — no pending `resolve_event` popup choice is required for you", StringComparison.Ordinal),
                $"FB#12(c): passive ProposingEmpireIndex=-1 and outbound ReceivingEmpireIndex!=self notices must stay informational alongside a pending inbound osmosis.");
        });

        Run("303. V069 Patrol #153 (FB#13): Curiosity inspect_definition Rejects Pre-Collection Loot Spoilers With Human-UI Rule & FoW-Safe map_pins Terrain Tags", () =>
        {
            // Exact Match 6 Turn 53 Empire 1 (Maya) snapshot:
            // Two Era 2 sea curiosities glowing through fog on explored Ocean tiles + one unexplored cloud curiosity
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 53;
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 76;
            v.Meta.WorldHeight = 43;
            v.EraAndCulture.CurrentEraIndex = 2;
            v.EraAndCulture.CurrentFactionName = "Civilization_Era2_MayaCivilization";
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 28 * 76 + 23, Column = 23, Row = 28, TerritoryIndex = 0, TerrainType = "TerrainType_Ocean", IsWater = true, VisibilityState = "ExploredFogged" },
                new() { TileIndex = 27 * 76 + 21, Column = 21, Row = 27, TerritoryIndex = 0, TerrainType = "TerrainType_Ocean", IsWater = true, VisibilityState = "ExploredFogged" }
            };
            v.Map.VisibleCollectibles = new List<CuriosityDto>
            {
                new() { CollectibleIndex = 11, CollectibleType = "Curiosity_Era2_World_Science02", DefinitionName = "Curiosity_Era2_World_Science02", TileIndex = 28 * 76 + 23, Column = 23, Row = 28, TerritoryIndex = 0, DetectedThroughFog = true, IsAvailableToCollect = true, IsVisible = true },
                new() { CollectibleIndex = 50, CollectibleType = "Curiosity_Era2_World_Money02", DefinitionName = "Curiosity_Era2_World_Money02", TileIndex = 27 * 76 + 21, Column = 21, Row = 27, TerritoryIndex = 0, DetectedThroughFog = true, IsAvailableToCollect = true, IsVisible = true },
                // Unexplored tile (not in ExploredHexTiles): must NOT leak Water/Land terrain!
                new() { CollectibleIndex = 99, CollectibleType = "Curiosity_Era2_World_Money01", DefinitionName = "Curiosity_Era2_World_Money01", TileIndex = 10 * 76 + 10, Column = 10, Row = 10, TerritoryIndex = 5, DetectedThroughFog = true, IsAvailableToCollect = true, IsVisible = true }
            };

            // (a) Calling inspect_definition(definitionType="resource", definitionName="Curiosity_Era2_World_Science02") short-circuits cleanly
            var (reqResCur, errResCur, codeResCur) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Curiosity_Era2_World_Science02" },
                v);
            Assert(reqResCur == null &&
                   codeResCur == "CuriosityNotInspectable" &&
                   errResCur != null &&
                   errResCur.Contains("ERROR [CuriosityNotInspectable]", StringComparison.Ordinal) &&
                   errResCur.Contains("LootTable", StringComparison.Ordinal) &&
                   errResCur.Contains("CollectIntel", StringComparison.Ordinal) &&
                   errResCur.Contains("(23,28) [Terr#0, Water: Ocean, GLOWING_THROUGH_FOG]", StringComparison.Ordinal) &&
                   !errResCur.Contains("Luxury11", StringComparison.Ordinal),
                $"FB#13(a): Curiosity passed under resource must return CuriosityNotInspectable without misleading Luxury hint. Got:\n{errResCur}");

            // (b) Calling inspect_definition(definitionType="curiosity", ...) also returns CuriosityNotInspectable (never bare InvalidDefinitionType)
            var (reqCurType, errCurType, codeCurType) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "curiosity", ["definitionName"] = "Curiosity_Era2_World_Money02" },
                v);
            Assert(reqCurType == null &&
                   codeCurType == "CuriosityNotInspectable" &&
                   errCurType != null &&
                   errCurType.Contains("(21,27) [Terr#0, Water: Ocean, GLOWING_THROUGH_FOG]", StringComparison.Ordinal),
                $"FB#13(b): definitionType='curiosity' must return CuriosityNotInspectable. Got:\n{errCurType}");

            // (c) map_pins(curiosities) shows Human-UI Curiosity Rule + explored terrain tag ONLY for explored hexes (zero FoW leak for unexplored cloud tile (10,10))
            string pinsOut = LiveMapDatabase.ExecuteMapPins(v, "curiosities", null);
            Assert(pinsOut.Contains("Human-UI Curiosity Rule", StringComparison.Ordinal) &&
                   pinsOut.Contains("NOT inspectable via `inspect_definition`", StringComparison.Ordinal) &&
                   pinsOut.Contains("**(23,28)** [Terr#0, Water: Ocean]", StringComparison.Ordinal) &&
                   pinsOut.Contains("**(21,27)** [Terr#0, Water: Ocean]", StringComparison.Ordinal) &&
                   pinsOut.Contains("**(10,10)** [Terr#5] **[GLOWING_THROUGH_FOG]**", StringComparison.Ordinal),
                $"FB#13(c): map_pins(curiosities) must display Human-UI Curiosity Rule and FoW-safe terrain tags only for explored hexes.\n{pinsOut}");

            // (d) Normal Luxury resource inspection remains intact, and FormatFailure fallback protects Curiosity_* DTOs
            var (reqLux, errLux, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "resource", ["definitionName"] = "Luxury12" },
                v);
            var (fbCode, fbText) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false,
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                DefinitionType = "resource",
                DefinitionName = "Curiosity_Era2_World_Science02"
            }, v);
            Assert(reqLux != null && errLux == null && reqLux.DefinitionName == "Luxury12" &&
                   fbCode == "CuriosityNotInspectable" && fbText.Contains("LootTable", StringComparison.Ordinal),
                $"FB#13(d): Luxury12 request must stay valid and FormatFailure must guard Curiosity_* DTOs. Got: {fbCode} / {fbText}");
        });

        Run("304. V069 Patrol #154 (FB#14): Era Transition advance_era, confirm_culture_change & Cultures Panel Expose EffectiveAtTurnEnd=True & Same-Turn Timing Rule", () =>
        {
            // Exact Match 6 Turn 53 Empire 3 (Ancient Greece -> Khmer):
            // Engine executes MajorEmpire.ChangeFaction + ApplyNextEra + PickCurrentEraStars ONLY at Turn End!
            var before = BuildBaseEra1View();
            before.Meta.BridgeVersion = "0.6.9";
            before.Meta.Turn = 53;
            before.Meta.EmpireIndex = 3;
            before.EraAndCulture.CurrentEraIndex = 2;
            before.EraAndCulture.CurrentFactionName = "Civilization_Era2_AncientGreece";
            before.EraAndCulture.EraStarsEarned = 7;
            before.EraAndCulture.EraStarsRequired = 7;
            before.EraAndCulture.IsNextEraUnlocked = true;

            var after = BuildBaseEra1View();
            after.Meta.BridgeVersion = "0.6.9";
            after.Meta.Turn = 53;
            after.Meta.EmpireIndex = 3;
            after.EraAndCulture.CurrentEraIndex = 2;
            after.EraAndCulture.CurrentFactionName = "Civilization_Era2_AncientGreece";
            after.EraAndCulture.HasChosenNextFaction = true;
            after.EraAndCulture.NextFactionName = "Civilization_Era3_KhmerEmpire";
            after.EraAndCulture.IsNextFactionConfirmed = true;
            after.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
            {
                IsChosen = true,
                IsConfirmed = true,
                NextFactionName = "Civilization_Era3_KhmerEmpire",
                NextFactionDisplayName = "Khmer"
            };

            // (a) advance_era (evolve_culture) diff exposes EffectiveAtTurnEnd=True and exact Turn-End timing rule
            var (okEv, evMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "ev_fb14", ActionType = "evolve_culture", Parameters = new() { ["factionName"] = "Civilization_Era3_KhmerEmpire" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                before, after);
            Assert(okEv &&
                   evMsg.Contains("EffectiveAtTurnEnd=`True`", StringComparison.Ordinal) &&
                   evMsg.Contains("Remaining actions this turn still run under your current Era `2` culture", StringComparison.Ordinal) &&
                   evMsg.Contains("TurnEndPass_ChangeFactionIfNecessary", StringComparison.Ordinal) &&
                   evMsg.Contains("star-tier reset", StringComparison.Ordinal) && !evMsg.Contains("0/3", StringComparison.Ordinal),
                $"FB#14(a): evolve_culture diff must expose EffectiveAtTurnEnd=True and Turn-End timing rule. Got:\n{evMsg}");

            // (b) confirm_culture_change diff also exposes EffectiveAtTurnEnd=True and Turn-End timing rule
            var pendingBefore = BuildBaseEra1View();
            pendingBefore.Meta.BridgeVersion = "0.6.9";
            pendingBefore.Meta.EmpireIndex = after.Meta.EmpireIndex;
            pendingBefore.Meta.Turn = after.Meta.Turn;
            pendingBefore.EraAndCulture.CurrentEraIndex = 2;
            pendingBefore.EraAndCulture.HasChosenNextFaction = true;
            pendingBefore.EraAndCulture.NextFactionName = "Civilization_Era3_KhmerEmpire";
            pendingBefore.EraAndCulture.IsNextFactionConfirmed = false;
            var (okCf, cfMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "cf_fb14", ActionType = "confirm_culture_change" },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                pendingBefore, after);
            Assert(okCf &&
                   cfMsg.Contains("CONFIRMED", StringComparison.Ordinal) &&
                   cfMsg.Contains("EffectiveAtTurnEnd=`True`", StringComparison.Ordinal) &&
                   cfMsg.Contains("TurnEndPass_ChangeFactionIfNecessary", StringComparison.Ordinal),
                $"FB#14(b): confirm_culture_change diff must expose EffectiveAtTurnEnd=True. Got:\n{cfMsg}");

            // (c) view_panel(tab="cultures") renders EffectiveAtTurnEnd=True + Same-Turn Timing Rule without fabricating next-Era thresholds
            string cultPanel = EnginePanelInspector.InspectPanel(after, "cultures", "");
            Assert(cultPanel.Contains("EffectiveAtTurnEnd=`True`", StringComparison.Ordinal) &&
                   cultPanel.Contains("Same-Turn Timing Rule", StringComparison.Ordinal) &&
                   cultPanel.Contains("Next-Era thresholds are never previewed in human UI before Turn End", StringComparison.Ordinal),
                $"FB#14(c): cultures panel must expose EffectiveAtTurnEnd=True and Same-Turn Timing Rule. Got:\n{cultPanel}");
        });

        Run("305. V069 Patrol #154 (FB#15): Independent People Open-Land vs Built-District Diagnostics, map_hex Tags & Already-Inside Closed-Border Distinction", () =>
        {
            // Exact Match 6 Turn 55 Empire 1 (Maya) Army 1744 @(25,36) inside Lulubi Terr#30 (MinorEmpireIndex=5, City Luluban)
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 55;
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 76;
            v.Meta.WorldHeight = 43;
            var army1744 = new ArmyCompleteState
            {
                ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 25, Row = 36,
                TileIndex = 36 * 76 + 25, TerritoryIndex = 30, MovementSpeed = 4f, CombatStrength = 54f,
                Units = new() { new() { UnitGuid = 1743UL, MovementRatio = 0.5f, LandSpeed = 4f } }
            };
            v.Military.OwnArmies = new() { army1744 };
            v.Map.ExploredTerritories = new()
            {
                new() { TerritoryIndex = 30, Name = "Kaffaljidhma", OwnerEmpireIndex = 5, SettlementGuid = 1369UL, SettlementStatus = "City", SettlementName = "Luluban", AdminCenterTileIndex = 35 * 76 + 24 },
                new() { TerritoryIndex = 31, Name = "BorderCamp", OwnerEmpireIndex = 2, SettlementStatus = "Camp" }
            };
            v.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 36 * 76 + 25, Column = 25, Row = 36, TerritoryIndex = 30, TerrainType = "TerrainType_Forest", Elevation = 4, VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 35 * 76 + 24, Column = 24, Row = 35, TerritoryIndex = 30, TerrainType = "TerrainType_Forest", Elevation = 4, DistrictName = "Extension_Base_CityCenter", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 36 * 76 + 24, Column = 24, Row = 36, TerritoryIndex = 30, TerrainType = "TerrainType_Prairie", Elevation = 5, DistrictName = "Extension_Base_Strategic01", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 37 * 76 + 23, Column = 23, Row = 37, TerritoryIndex = 30, TerrainType = "TerrainType_Prairie", Elevation = 5, DistrictName = "Extension_Base_Science", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 36 * 76 + 26, Column = 26, Row = 36, TerritoryIndex = 31, TerrainType = "TerrainType_Forest", Elevation = 4, DistrictName = "Extension_Camp_CampCenter", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };
            v.Diplomacy.KnownMinorFactions = new()
            {
                new() { MinorEmpireIndex = 5, Name = "Lulubi", Status = "InDecline", IsPeaceful = false, CurrentPermission = "NonAggression, AllowInvestment" }
            };

            const string rawMinorErr = "Pathfinding failed to tileIndex=2835 (status=Fail, steps=0): Territory #30 is already claimed by Empire #5 (closed borders block entry). Do not repeat tileIndex=2835; pick another tile or toggle_auto_explore.";
            var moveScience = new GameActionCommandDto
            {
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "1744", ["tileIndex"] = (37 * 76 + 23).ToString() }
            };

            // (a) move_army onto Lulubi's built Research Quarter strips bogus closed-borders text and never suggests OpenBorders
            string minorMoveDiag = SimulationOrderToolHandler.EnhanceBridgeError(moveScience, rawMinorErr, v);
            Assert(!minorMoveDiag.Contains("(closed borders block entry)", StringComparison.OrdinalIgnoreCase) &&
                   !minorMoveDiag.Contains("sign `OpenBorders`", StringComparison.OrdinalIgnoreCase) &&
                   minorMoveDiag.Contains("Lulubi", StringComparison.Ordinal) &&
                   minorMoveDiag.Contains("borders are NOT closed on open land", StringComparison.Ordinal) &&
                   minorMoveDiag.Contains("Extension_Base_Science", StringComparison.Ordinal) &&
                   minorMoveDiag.Contains("Independent People Built-District Note", StringComparison.Ordinal),
                $"FB#15(a): Minor built-district move rejection must strip closed-borders claim and name Extension_Base_Science. Got:\n{minorMoveDiag}");

            // (b) map_route blocked preview onto Lulubi City Center (24,35) also strips closed-borders text and names CityCenter
            string minorRouteOut = LiveMapDatabase.FormatRoutePreview(
                v, army1744, 24, 35,
                new RoutePreviewResponseDto
                {
                    Succeeded = false,
                    ArmyGuid = 1744UL,
                    TargetTileIndex = 35 * 76 + 24,
                    Message = "Pathfinding failed to tileIndex=2684 (status=Fail, steps=0): Territory #30 is already claimed by Empire #5 (closed borders block entry)."
                });
            Assert(!minorRouteOut.Contains("(closed borders block entry)", StringComparison.OrdinalIgnoreCase) &&
                   minorRouteOut.Contains("Independent People Built-District Blocker", StringComparison.Ordinal) &&
                   minorRouteOut.Contains("Extension_Base_CityCenter", StringComparison.Ordinal),
                $"FB#15(b): map_route blocked preview onto Minor CityCenter must replace closed-borders text. Got:\n{minorRouteOut}");

            // (c) map_hex marks Lulubi built districts [ForeignDistrict:no-move_army] while open (25,36) & unwalled Outpost Camp (26,36) stay unmarked
            string hexOut = LiveMapDatabase.ExecuteMapHex(v, x: null, y: null, armyId: 1744UL, territoryId: null, radius: 2);
            Assert(hexOut.Contains("`Extension_Base_CityCenter` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   hexOut.Contains("`Extension_Base_Strategic01` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   hexOut.Contains("`Extension_Base_Science` [ForeignDistrict:no-move_army]", StringComparison.Ordinal) &&
                   hexOut.Contains("Built:Outpost (`Extension_Camp_CampCenter`) |", StringComparison.Ordinal) &&
                   !hexOut.Contains("Extension_Camp_CampCenter`) [ForeignDistrict:no-move_army]", StringComparison.Ordinal),
                $"FB#15(c): map_hex must tag foreign built City districts [ForeignDistrict:no-move_army] without tagging unwalled Camps.\n{hexOut}");

            // (d) Already-inside genuinely closed-border Major Empire territory distinguishes interior movement denial from border entry
            var vClosed = BuildBaseEra1View();
            vClosed.Meta.EmpireIndex = 1;
            vClosed.Meta.WorldWidth = 76;
            var trappedArmy = new ArmyCompleteState { ArmyGuid = 2001UL, OwnerEmpireIndex = 1, Column = 10, Row = 10, TileIndex = 10 * 76 + 10, TerritoryIndex = 12, MovementSpeed = 4f };
            vClosed.Military.OwnArmies = new() { trappedArmy };
            vClosed.Map.ExploredTerritories = new() { new() { TerritoryIndex = 12, Name = "PersiaCore", OwnerEmpireIndex = 0, SettlementStatus = "City" } };
            vClosed.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 10 * 76 + 10, Column = 10, Row = 10, TerritoryIndex = 12, TerrainType = "TerrainType_Prairie" },
                new() { TileIndex = 10 * 76 + 11, Column = 11, Row = 10, TerritoryIndex = 12, TerrainType = "TerrainType_Prairie" }
            };
            vClosed.Diplomacy.MajorRelations = new() { new() { OtherEmpireIndex = 0, DiplomaticState = "Peace", ActiveAgreements = "ClosedBorder" } };
            string trappedMoveDiag = SimulationOrderToolHandler.EnhanceBridgeError(
                new GameActionCommandDto { ActionType = "move_army", Parameters = new() { ["armyGuid"] = "2001", ["tileIndex"] = (10 * 76 + 11).ToString() } },
                "Pathfinding failed to tileIndex=771 (status=Fail, steps=0): Territory #12 is already claimed by Empire #0 (closed borders block entry).",
                vClosed);
            Assert(!trappedMoveDiag.Contains("(closed borders block entry)", StringComparison.OrdinalIgnoreCase) &&
                   trappedMoveDiag.Contains("Interior Closed-Border Note", StringComparison.Ordinal) &&
                   trappedMoveDiag.Contains("ALREADY inside closed-border Terr#12", StringComparison.Ordinal) &&
                   trappedMoveDiag.Contains("NOT external border entry", StringComparison.Ordinal) &&
                   trappedMoveDiag.Contains("exit toward", StringComparison.Ordinal),
                $"FB#15(d): Army already inside closed-border Major territory must get interior movement denial wording (not border entry). Got:\n{trappedMoveDiag}");
        });

        Run("306. V069 Patrol #155 (FB#16): found_outpost TerritoryAlreadyClaimed Reconciles Simultaneous-Turn Claimant With Strict FoW AdminCenter Guard", () =>
        {
            // Exact Match 6 Turn 60 Empire 1 (Umayyad) vs Empire 2 (Mauryans) simultaneous-turn race on Terr#29 Ebla:
            // E2 founded Outpost #2155 @(20,33) 1 second before E1 called found_outpost(armyId=1744, x=23, y=36).
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 60;
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 76;
            v.Meta.WorldHeight = 43;
            v.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 2, OtherEmpireName = "Mauryans", OtherFactionName = "Civilization_Era2_MauryanEmpire", DiplomaticState = "Peace" }
            };
            v.Military.OwnArmies = new()
            {
                new() { ArmyGuid = 1744UL, OwnerEmpireIndex = 1, Column = 23, Row = 36, TileIndex = 36 * 76 + 23, TerritoryIndex = 29, MovementSpeed = 4f }
            };
            v.Map.ExploredTerritories = new()
            {
                new()
                {
                    TerritoryIndex = 29, Name = "Ebla", OwnerEmpireIndex = 2,
                    SettlementGuid = 2155UL, SettlementStatus = "BeingSettled",
                    Claimed = true, AdminCenterTileIndex = 33 * 76 + 20, SettleInfluenceCost = 103f
                }
            };
            v.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 36 * 76 + 23, Column = 23, Row = 36, TerritoryIndex = 29, TerrainType = "TerrainType_Forest", VisibilityState = "LiveVisible" },
                new() { TileIndex = 33 * 76 + 20, Column = 20, Row = 33, TerritoryIndex = 29, TerrainType = "TerrainType_Forest", VisibilityState = "ExploredFogged" }
            };
            var cmd = new GameActionCommandDto
            {
                ActionType = "found_outpost",
                Parameters = new() { ["armyGuid"] = "1744", ["tileIndex"] = (36 * 76 + 23).ToString() }
            };
            const string rawErr = "Order OrderArmySettle returned Invalid: engine rejected the order. [EngineDiagnostics: FailureCode=TerritoryAlreadyClaimed FailureFlags=TerritoryAlreadyClaimed | TargetTile=2759; InfluenceCost=103]";

            // (a) When refreshed view shows Terr#29 Owner=E2 and (20,33) IS explored, surface live claimant, status & AdminCenter@(20,33)
            string diagExplored = SimulationOrderToolHandler.EnhanceBridgeError(cmd, rawErr, v);
            Assert(diagExplored.Contains("LiveTerritoryState", StringComparison.Ordinal) &&
                   diagExplored.Contains("Terr#29 `Ebla` is now **CLAIMED**", StringComparison.Ordinal) &&
                   diagExplored.Contains("Mauryans", StringComparison.Ordinal) &&
                   diagExplored.Contains("Status=BeingSettled", StringComparison.Ordinal) &&
                   diagExplored.Contains("AdminCenter=`(20,33)`", StringComparison.Ordinal) &&
                   diagExplored.Contains("settlementId=`2155`", StringComparison.Ordinal) &&
                   diagExplored.Contains("simultaneous-turn play", StringComparison.Ordinal),
                $"FB#16(a): TerritoryAlreadyClaimed must reconcile refreshed claimant and explored AdminCenter. Got:\n{diagExplored}");

            // (b) Strict Anti-Cheat FoW check: when AdminCenterTileIndex (20,33) is UNEXPLORED, NEVER leak (20,33) or settlementId=2155!
            v.Map.ExploredHexTiles.RemoveAll(h => h.TileIndex == 33 * 76 + 20);
            string diagCloud = SimulationOrderToolHandler.EnhanceBridgeError(cmd, rawErr, v);
            Assert(diagCloud.Contains("Terr#29 `Ebla` is now **CLAIMED**", StringComparison.Ordinal) &&
                   diagCloud.Contains("Mauryans", StringComparison.Ordinal) &&
                   diagCloud.Contains("outpost/settlement location under unexplored cloud", StringComparison.Ordinal) &&
                   !diagCloud.Contains("(20,33)", StringComparison.Ordinal) &&
                   !diagCloud.Contains("2155", StringComparison.Ordinal),
                $"FB#16(b): Unexplored AdminCenter must NEVER leak coordinates or settlementId. Got:\n{diagCloud}");

            // (c) Race-lag fallback when refreshed snapshot still has OwnerEmpireIndex=-1: explain simultaneous-turn claim honestly without fabricating an owner
            v.Map.ExploredTerritories[0].OwnerEmpireIndex = -1;
            v.Map.ExploredTerritories[0].Claimed = false;
            v.Map.ExploredTerritories[0].SettlementStatus = string.Empty;
            string diagLag = SimulationOrderToolHandler.EnhanceBridgeError(cmd, rawErr, v);
            Assert(diagLag.Contains("LiveTerritoryState: Terr#29 was just claimed mid-turn by another empire in simultaneous-turn play", StringComparison.Ordinal) &&
                   diagLag.Contains("map_atlas(scope=\"unclaimed\")", StringComparison.Ordinal) &&
                   !diagLag.Contains("Mauryans", StringComparison.Ordinal),
                $"FB#16(c): Unpropagated snapshot fallback must explain simultaneous-turn claim honestly without fabricating claimant. Got:\n{diagLag}");
        });

        Run("307. V069 Patrol #156 (FB#17): inspect_definition(civic) Auto-Resolves Choice DefinitionNames (Civics_*_Choice01) & [L2.6] Clarifies Parent+Choice", () =>
        {
            // Exact Match 6 Turn 62 Empire 1 (Umayyad) snapshot:
            // [L2.6] lists Religious Minorities (Civics_Religion04) with choices Civics_Religion04_Choice01 / Choice02
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.9";
            v.Meta.Turn = 62;
            v.Meta.EmpireIndex = 1;
            v.CultureAndCivics.EnactCivicInfluenceCost = 158f;
            v.CultureAndCivics.CanAffordEnactCivic = true;
            v.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Religion04",
                    LocalizedName = "Religious Minorities",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion04_Choice01", LocalizedName = "Taxed Minorities", IdeologicalShift = "Economic +5" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion04_Choice02", LocalizedName = "Untaxed Minorities", IdeologicalShift = "Order -5" }
                    }
                },
                // Non-_ChoiceNN suffix civic choice resolved purely via live view.CultureAndCivics.Civics lookup
                new()
                {
                    DefinitionName = "Civics_CustomLaw",
                    LocalizedName = "Custom Law",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_CustomLaw_VariantAlpha", LocalizedName = "Alpha Decree" }
                    }
                }
            };

            // (a) Passing choice DefinitionName directly in definitionName resolves to parent + choice via live view lookup
            var (reqCh1, errCh1, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "civic", ["definitionName"] = "Civics_Religion04_Choice01" },
                v);
            Assert(reqCh1 != null && errCh1 == null &&
                   reqCh1.DefinitionName == "Civics_Religion04" &&
                   reqCh1.ChoiceName == "Civics_Religion04_Choice01",
                $"FB#17(a): Civics_Religion04_Choice01 must resolve to parent Civics_Religion04 + choice Civics_Religion04_Choice01. Got: def={reqCh1?.DefinitionName}, ch={reqCh1?.ChoiceName}, err={errCh1}");

            // (b) Regex fallback resolves unlisted/future _ChoiceNN civic choice even when absent from view.CultureAndCivics.Civics
            var (reqUnlisted, errUnlisted, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "civic", ["definitionName"] = "Civics_Economy05_Choice02" },
                v);
            Assert(reqUnlisted != null && errUnlisted == null &&
                   reqUnlisted.DefinitionName == "Civics_Economy05" &&
                   reqUnlisted.ChoiceName == "Civics_Economy05_Choice02",
                $"FB#17(b): Unlisted _ChoiceNN civic choice must auto-split via deterministic fallback. Got: def={reqUnlisted?.DefinitionName}, ch={reqUnlisted?.ChoiceName}");

            // (c) Non-_ChoiceNN suffix choice resolves via live view lookup, AND parent + numeric choiceIndex resolves to engine choice Name
            var (reqCustom, errCustom, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "civic", ["definitionName"] = "Civics_CustomLaw_VariantAlpha" },
                v);
            var (reqIdx, errIdx, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string, string> { ["definitionType"] = "civic", ["definitionName"] = "Civics_Religion04", ["choiceName"] = "1" },
                v);
            Assert(reqCustom != null && errCustom == null &&
                   reqCustom.DefinitionName == "Civics_CustomLaw" &&
                   reqCustom.ChoiceName == "Civics_CustomLaw_VariantAlpha" &&
                   reqIdx != null && errIdx == null &&
                   reqIdx.DefinitionName == "Civics_Religion04" &&
                   reqIdx.ChoiceName == "Civics_Religion04_Choice02",
                $"FB#17(c): Non-standard choice name and numeric choice index must resolve cleanly. Got custom=({reqCustom?.DefinitionName},{reqCustom?.ChoiceName}), idx=({reqIdx?.DefinitionName},{reqIdx?.ChoiceName})");

            // (d) [L2.6] HUD renders both parent Civics_Religion04 & choices and clarifies both forms work in inspect_definition
            var (prompt, _) = TurnPromptAssembler.Assemble(v, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("Unlocked Pending Civics (2)", StringComparison.Ordinal) &&
                   prompt.Contains("parent `Civics_...` + choice `Civics_..._ChoiceNN` — both forms accepted by `inspect_definition(definitionType=\"civic\")`", StringComparison.Ordinal) &&
                   prompt.Contains("Religious Minorities (`Civics_Religion04`)", StringComparison.Ordinal) &&
                   prompt.Contains("Civics_Religion04_Choice01", StringComparison.Ordinal) &&
                   prompt.Contains("Civics_Religion04_Choice02", StringComparison.Ordinal),
                $"FB#17(d): [L2.6] must display parent+choice pairs and inspect_definition guidance.");
        });
    }
}
